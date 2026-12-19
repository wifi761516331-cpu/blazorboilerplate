using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.Persistence;

/// <summary>类型化设置服务（Smartstore Setting 模式）：强类型读写，值 JSON 序列化存库。</summary>
public interface ISettingsService
{
    /// <summary>读取设置键的原始字符串值（同步；仅建议在非请求路径使用）。</summary>
    string? GetString(string key);

    /// <summary>读取设置键的原始字符串值（推荐用于请求路径，不阻塞线程池）。</summary>
    Task<string?> GetStringAsync(string key, CancellationToken ct = default);

    /// <summary>写入设置键（同步；仅建议在非请求路径使用）。</summary>
    void SetString(string key, string value);

    /// <summary>写入设置键（推荐用于请求路径，不阻塞线程池）。</summary>
    Task SetStringAsync(string key, string value, CancellationToken ct = default);

    /// <summary>删除指定配置键（模块卸载重置配置时调用；同步）。</summary>
    void Delete(string key);

    /// <summary>删除指定配置键（推荐用于请求路径，不阻塞线程池）。</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>失效指定键的缓存（下次读取回源数据库）。域事件处理器调用。</summary>
    void Invalidate(string key);

    /// <summary>读取全部设置（同步）。</summary>
    IReadOnlyDictionary<string, string> GetAll();

    /// <summary>读取全部设置（推荐用于请求路径）。</summary>
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct = default);
}

/// <summary>
/// 基于 PlatformDbContext 的设置服务：进程级缓存由 BlazorBoilerplate 缓存层提供，
/// 写后同步失效，域事件处理器也可按 key 精确失效。
/// </summary>
public sealed class SettingsService(
    Func<PlatformDbContext> dbFactory,
    ILogger<SettingsService> logger,
    ICacheManager? cache = null) : ISettingsService
{
    private const string CacheEnabledKey = "settings.cacheEnabled";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public string? GetString(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // 同步入口仅供启动期/后台任务等非请求路径使用；
        // 请求路径请改用 GetStringAsync，避免占用线程池线程。
        return GetStringAsync(key, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public async Task<string?> GetStringAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (string.Equals(key, CacheEnabledKey, StringComparison.OrdinalIgnoreCase))
            return await ReadCachedAsync(key, ct).ConfigureAwait(false);

        return await IsCacheEnabledAsync(ct).ConfigureAwait(false)
            ? await ReadCachedAsync(key, ct).ConfigureAwait(false)
            : await LoadDbAsync(key, ct).ConfigureAwait(false);
    }

    private async Task<bool> IsCacheEnabledAsync(CancellationToken ct)
    {
        var raw = await ReadCachedAsync(CacheEnabledKey, ct).ConfigureAwait(false);
        return !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 读缓存：走 ICacheManager 的异步重载（内部使用 Lazy&lt;Task&gt; 并发合并），
    /// 避免同步重载里的 GetAwaiter().GetResult() 阻塞线程池。
    /// </summary>
    private async Task<string?> ReadCachedAsync(string key, CancellationToken ct)
    {
        if (cache is null)
            return await LoadDbAsync(key, ct).ConfigureAwait(false);

        var wrapper = await cache.GetOrCreateAsync(
            CacheKeyFor(key),
            async _ => new SettingCacheValue(await LoadDbAsync(key, ct).ConfigureAwait(false)),
            ct).ConfigureAwait(false);
        return wrapper?.Value;
    }

    public void SetString(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // 同步入口保留给启动期/后台任务等非请求路径；请求路径请用 SetStringAsync。
        SetStringAsync(key, value, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public async Task SetStringAsync(string key, string value, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var db = dbFactory();
            var record = await db.Settings.FindAsync([key], ct).ConfigureAwait(false);
            if (record is null)
                await db.Settings.AddAsync(new PlatformSetting { Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow }, ct).ConfigureAwait(false);
            else
            {
                record.Value = value;
                record.UpdatedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }

        cache?.Set(CacheKeyFor(key), new SettingCacheValue(value));
    }

    public void Delete(string key)
    {
        // 同 SetString：同步入口仅供非请求路径，请求路径请用 DeleteAsync。
        DeleteAsync(key, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var db = dbFactory();
            var record = await db.Settings.FindAsync([key], ct).ConfigureAwait(false);
            if (record is not null)
            {
                db.Settings.Remove(record);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            Gate.Release();
        }

        Invalidate(key);
    }

    public void Invalidate(string key) => cache?.Remove(CacheKeyFor(key).Key);

    public IReadOnlyDictionary<string, string> GetAll() =>
        GetAllAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = dbFactory();
        return await db.Settings.AsNoTracking().ToDictionaryAsync(r => r.Key, r => r.Value, ct).ConfigureAwait(false);
    }

    private async Task<string?> LoadDbAsync(string key, CancellationToken ct)
    {
        try
        {
            await using var db = dbFactory();
            return await db.Settings.AsNoTracking()
                .Where(r => r.Key == key)
                .Select(r => r.Value)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "读取设置 {Key} 失败", key);
            return null;
        }
    }

    private static CacheKey CacheKeyFor(string key) => new("settings:value:" + key, CacheTtl);

    private sealed record SettingCacheValue(string? Value);
}

/// <summary>类型化读取扩展方法，供各业务模块读取声明式模块配置（未配置或非法值时安全回退默认值）。</summary>
public static class SettingsServiceExtensions
{
    public static string GetStringOrDefault(this ISettingsService? settings, string key, string defaultValue)
    {
        var raw = settings?.GetString(key);
        return string.IsNullOrWhiteSpace(raw) ? defaultValue : raw.Trim();
    }

    public static int GetInt(this ISettingsService? settings, string key, int defaultValue, int min = int.MinValue, int max = int.MaxValue)
    {
        var raw = settings?.GetString(key);
        var val = int.TryParse(raw, out var parsed) ? parsed : defaultValue;
        return Math.Clamp(val, min, max);
    }

    public static bool GetBool(this ISettingsService? settings, string key, bool defaultValue)
    {
        var raw = settings?.GetString(key);
        if (string.IsNullOrWhiteSpace(raw))
            return defaultValue;
        if (bool.TryParse(raw, out var parsed))
            return parsed;
        return defaultValue;
    }

    /// <summary>异步读取字符串（未配置时回退默认值）。</summary>
    public static async Task<string> GetStringOrDefaultAsync(this ISettingsService? settings, string key, string defaultValue, CancellationToken ct = default)
    {
        var raw = settings is null ? null : await settings.GetStringAsync(key, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(raw) ? defaultValue : raw.Trim();
    }

    /// <summary>异步读取整数（未配置或非法值时回退默认值，并做区间钳制）。</summary>
    public static async Task<int> GetIntAsync(this ISettingsService? settings, string key, int defaultValue, int min = int.MinValue, int max = int.MaxValue, CancellationToken ct = default)
    {
        var raw = settings is null ? null : await settings.GetStringAsync(key, ct).ConfigureAwait(false);
        var val = int.TryParse(raw, out var parsed) ? parsed : defaultValue;
        return Math.Clamp(val, min, max);
    }

    /// <summary>异步读取布尔值（未配置或非法值时回退默认值）。</summary>
    public static async Task<bool> GetBoolAsync(this ISettingsService? settings, string key, bool defaultValue, CancellationToken ct = default)
    {
        var raw = settings is null ? null : await settings.GetStringAsync(key, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(raw))
            return defaultValue;
        return bool.TryParse(raw, out var parsed) ? parsed : defaultValue;
    }
}
