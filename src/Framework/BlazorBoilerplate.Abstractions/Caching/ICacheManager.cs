using System.Diagnostics.CodeAnalysis;

namespace BlazorBoilerplate.Abstractions.Caching;

/// <summary>
/// 进程级缓存契约（共享程序集契约，模块容器经宿主桥接获得同一单例）。
/// GetOrCreate 使用 Lazy/Task 合并并发回源，避免缓存击穿。
/// </summary>
public interface ICacheManager
{
    bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value);

    T? Get<T>(string key);

    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    T? GetOrCreate<T>(string key, Func<T> factory, TimeSpan? expiration = null);

    T? GetOrCreate<T>(CacheKey key, Func<T> factory);

    Task<T?> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan? expiration = null,
        CancellationToken ct = default);

    Task<T?> GetOrCreateAsync<T>(CacheKey key, Func<CancellationToken, Task<T>> factory, CancellationToken ct = default);

    void Set<T>(string key, T value, TimeSpan? expiration = null);

    void Set<T>(CacheKey key, T value);

    void Remove(string key);

    /// <summary>按前缀批量失效（模块卸载、实体更新后清关联读模型缓存）。</summary>
    void RemoveByPrefix(string prefix);

    void Clear();

    IReadOnlyCollection<string> Keys(string? prefix = null);
}
