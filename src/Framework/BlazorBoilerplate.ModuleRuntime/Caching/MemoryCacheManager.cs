using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.ModuleRuntime.Caching;

/// <summary>
/// 进程内存缓存：IMemoryCache + CancellationTokenSource 分组失效 + Lazy&lt;Task&gt; 并发合并。
/// 集群模式下自动对接 <see cref="ICacheInvalidationBus"/>，将 Remove / RemoveByPrefix / Clear 广播至其余副本，
/// 收到其他副本广播时仅执行本地失效（不二次广播），彻底消除多副本本地缓存脏读；单机模式零开销。
/// </summary>
public sealed class MemoryCacheManager : ICacheManager, IDisposable
{
    private readonly IMemoryCache _memoryCache;
    private readonly IOptions<CacheManagerOptions> _options;
    private readonly ILogger<MemoryCacheManager> _logger;
    private readonly ICacheInvalidationBus? _invalidationBus;
    private readonly IDisposable? _invalidationSubscription;
    private readonly ConcurrentDictionary<string, byte> _keys = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _prefixTokens = new(StringComparer.Ordinal);
    private CancellationTokenSource _clearToken = new();

    public MemoryCacheManager(
        IMemoryCache memoryCache,
        IOptions<CacheManagerOptions> options,
        ILogger<MemoryCacheManager> logger,
        ICacheInvalidationBus? invalidationBus = null)
    {
        _memoryCache = memoryCache;
        _options = options;
        _logger = logger;
        _invalidationBus = invalidationBus is { IsEnabled: true } ? invalidationBus : null;
        _invalidationSubscription = _invalidationBus?.Subscribe(OnRemoteInvalidation);
    }

    private CacheManagerOptions Current => _options.Value;

    public bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        value = default!;
        if (!Current.Enabled || !_memoryCache.TryGetValue(key, out EntryState? state) || state?.Lazy is not Lazy<Task<T?>> lazy)
            return false;

        var task = lazy.Value;
        if (!task.IsCompletedSuccessfully)
            return false;

        var result = task.GetAwaiter().GetResult();
        if (result is null)
            return false;

        value = result;
        return true;
    }

    public T? Get<T>(string key) => TryGet<T>(key, out var value) ? value : default;

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Get<T>(key));
    }

    public T? GetOrCreate<T>(string key, Func<T> factory, TimeSpan? expiration = null) =>
        GetOrCreateAsync(key, _ => Task.FromResult(factory()), expiration, CancellationToken.None)
            .GetAwaiter().GetResult();

    public T? GetOrCreate<T>(CacheKey key, Func<T> factory) => GetOrCreate(key.Key, factory, key.Expiration);

    public async Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? expiration = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        if (!Current.Enabled)
            return await factory(ct).ConfigureAwait(false);

        var ttl = expiration ?? Current.DefaultExpiration;
        if (ttl <= TimeSpan.Zero)
        {
            RemoveLocal(key);
            return await factory(ct).ConfigureAwait(false);
        }

        var token = GetPrefixToken(GetPrefix(key));
        var lazy = new Lazy<Task<T?>>(
            () => LoadAsync(factory),
            LazyThreadSafetyMode.ExecutionAndPublication);
        var candidate = new EntryState(lazy);

        var actual = _memoryCache.GetOrCreate(key, entry =>
        {
            ConfigureEntry(entry, key, ttl, token.Token, lazy);
            return candidate;
        });

        if (actual is not EntryState entryState || entryState.Lazy is not Lazy<Task<T?>> typed)
        {
            RemoveLocal(key);
            return await factory(ct).ConfigureAwait(false);
        }

        try
        {
            var result = await typed.Value.WaitAsync(ct).ConfigureAwait(false);
            if (result is null)
                RemoveLocal(key);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            RemoveLocal(key);
            throw;
        }
    }

    public Task<T?> GetOrCreateAsync<T>(CacheKey key, Func<CancellationToken, Task<T>> factory, CancellationToken ct = default) =>
        GetOrCreateAsync(key.Key, factory, key.Expiration, ct);

    public void Set<T>(string key, T value, TimeSpan? expiration = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!Current.Enabled)
            return;

        var ttl = expiration ?? Current.DefaultExpiration;
        if (ttl <= TimeSpan.Zero)
        {
            RemoveLocal(key);
            return;
        }

        var token = GetPrefixToken(GetPrefix(key));
        var lazy = new Lazy<Task<T?>>(() => Task.FromResult<T?>(value));
        _memoryCache.Set(key, new EntryState(lazy), BuildOptions(key, ttl, token.Token, lazy));
        _keys.TryAdd(key, 0);
        // 显式覆盖写入时通知其他副本失效旧值（本副本因过滤自身 InstanceId 会保留新值）
        _invalidationBus?.PublishRemove(key);
    }

    public void Set<T>(CacheKey key, T value) => Set(key.Key, value, key.Expiration);

    public void Remove(string key)
    {
        RemoveLocal(key);
        _invalidationBus?.PublishRemove(key);
    }

    public void RemoveByPrefix(string prefix)
    {
        RemoveByPrefixLocal(prefix);
        _invalidationBus?.PublishRemoveByPrefix(prefix);
    }

    public void Clear()
    {
        ClearLocal();
        _invalidationBus?.PublishClear();
    }

    private void RemoveLocal(string key)
    {
        _memoryCache.Remove(key);
        _keys.TryRemove(key, out _);
    }

    private void RemoveByPrefixLocal(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        foreach (var pair in _prefixTokens.ToArray())
        {
            if (!pair.Key.StartsWith(prefix, StringComparison.Ordinal) ||
                !_prefixTokens.TryRemove(pair.Key, out var token))
                continue;
            try
            {
                token.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                token.Dispose();
            }
        }

        foreach (var key in _keys.Keys.ToArray())
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
                RemoveLocal(key);
        }
    }

    private void ClearLocal()
    {
        var old = Interlocked.Exchange(ref _clearToken, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();

        foreach (var pair in _prefixTokens.ToArray())
        {
            if (_prefixTokens.TryRemove(pair.Key, out var token))
            {
                try { token.Cancel(); }
                catch (ObjectDisposedException) { }
                token.Dispose();
            }
        }

        foreach (var key in _keys.Keys.ToArray())
            _memoryCache.Remove(key);
        _keys.Clear();
    }

    private void OnRemoteInvalidation(CacheInvalidationMessage message)
    {
        switch (message.Kind)
        {
            case CacheInvalidationKind.Key when !string.IsNullOrWhiteSpace(message.Target):
                RemoveLocal(message.Target);
                break;
            case CacheInvalidationKind.Prefix when !string.IsNullOrWhiteSpace(message.Target):
                RemoveByPrefixLocal(message.Target);
                break;
            case CacheInvalidationKind.Clear:
                ClearLocal();
                break;
        }
    }

    public void Dispose()
    {
        _invalidationSubscription?.Dispose();
    }

    public IReadOnlyCollection<string> Keys(string? prefix = null) =>
        string.IsNullOrEmpty(prefix)
            ? _keys.Keys.ToArray()
            : _keys.Keys.Where(k => k.StartsWith(prefix!, StringComparison.Ordinal)).ToArray();

    private void ConfigureEntry<T>(ICacheEntry entry, string key, TimeSpan ttl, CancellationToken token, Lazy<Task<T?>> lazy)
    {
        entry.AbsoluteExpirationRelativeToNow = ttl;
        if (token.CanBeCanceled)
            entry.AddExpirationToken(new CancellationChangeToken(token));
        entry.RegisterPostEvictionCallback(
            static (_, _, _, state) =>
            {
                var eviction = (EvictionState)state!;
                eviction.Cache.OnEvicted(eviction.Key, eviction.Lazy);
            },
            new EvictionState(this, key, lazy));
        _keys.TryAdd(key, 0);
    }

    private MemoryCacheEntryOptions BuildOptions<T>(string key, TimeSpan ttl, CancellationToken token, Lazy<Task<T?>> lazy)
    {
        var options = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl };
        if (token.CanBeCanceled)
            options.AddExpirationToken(new CancellationChangeToken(token));
        options.RegisterPostEvictionCallback(
            static (_, _, _, state) =>
            {
                var eviction = (EvictionState)state!;
                eviction.Cache.OnEvicted(eviction.Key, eviction.Lazy);
            },
            new EvictionState(this, key, lazy));
        return options;
    }

    private void OnEvicted(string key, object lazy)
    {
        if (_memoryCache.TryGetValue(key, out EntryState? current) && ReferenceEquals(current?.Lazy, lazy))
            return;
        _keys.TryRemove(key, out _);
        _logger.LogTrace("缓存项 {Key} 已失效", key);
    }

    private CancellationTokenSource GetPrefixToken(string prefix)
    {
        var clearToken = _clearToken.Token;
        return _prefixTokens.GetOrAdd(prefix, _ => CancellationTokenSource.CreateLinkedTokenSource(clearToken));
    }

    private static string GetPrefix(string key)
    {
        var index = key.IndexOf(':');
        return index > 0 ? key[..index] : key;
    }

    private static async Task<T?> LoadAsync<T>(Func<CancellationToken, Task<T>> factory) =>
        await factory(CancellationToken.None).ConfigureAwait(false);

    private sealed class EntryState(object lazy)
    {
        public object Lazy { get; } = lazy;
    }

    private sealed record EvictionState(MemoryCacheManager Cache, string Key, object Lazy);
}
