using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.Persistence;

/// <summary>类型化设置服务（Smartstore Setting 模式）：强类型读写，值 JSON 序列化存库。</summary>
public interface ISettingsService
{
    T? Get<T>(string key) where T : class;
    void Set<T>(string key, T value) where T : class;
    string? GetString(string key);
    void SetString(string key, string value);

    /// <summary>删除指定配置键（模块卸载重置配置时调用）。</summary>
    void Delete(string key);

    /// <summary>失效指定键的缓存（下次读取回源数据库）。域事件处理器调用。</summary>
    void Invalidate(string key);

    IReadOnlyDictionary<string, string> GetAll();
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
        if (string.Equals(key, CacheEnabledKey, StringComparison.OrdinalIgnoreCase))
            return ReadCached(key);

        return IsCacheEnabled() ? ReadCached(key) : LoadDb(key);
    }

    private bool IsCacheEnabled()
    {
        var raw = ReadCached(CacheEnabledKey);
        return !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
    }

    private string? ReadCached(string key)
    {
        var wrapper = cache?.GetOrCreate(CacheKeyFor(key), () => new SettingCacheValue(LoadDb(key)));
        return wrapper?.Value;
    }

    public void SetString(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        Gate.Wait();
        try
        {
            using var db = dbFactory();
            var record = db.Settings.Find(key);
            if (record is null)
                db.Settings.Add(new PlatformSetting { Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow });
            else
            {
                record.Value = value;
                record.UpdatedAt = DateTimeOffset.UtcNow;
            }
            db.SaveChanges();
        }
        finally
        {
            Gate.Release();
        }

        cache?.Set(CacheKeyFor(key), new SettingCacheValue(value));
    }

    public void Delete(string key)
    {
        Gate.Wait();
        try
        {
            using var db = dbFactory();
            var record = db.Settings.Find(key);
            if (record is not null)
            {
                db.Settings.Remove(record);
                db.SaveChanges();
            }
        }
        finally
        {
            Gate.Release();
        }

        Invalidate(key);
    }

    public void Invalidate(string key) => cache?.Remove(CacheKeyFor(key).Key);

    public T? Get<T>(string key) where T : class
    {
        var json = GetString(key);
        if (string.IsNullOrEmpty(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "设置 {Key} 反序列化失败", key);
            return null;
        }
    }

    public void Set<T>(string key, T value) where T : class =>
        SetString(key, JsonSerializer.Serialize(value, JsonOptions));

    public IReadOnlyDictionary<string, string> GetAll()
    {
        using var db = dbFactory();
        return db.Settings.ToDictionary(r => r.Key, r => r.Value);
    }

    private string? LoadDb(string key)
    {
        try
        {
            using var db = dbFactory();
            return db.Settings.AsNoTracking().FirstOrDefault(r => r.Key == key)?.Value;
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
}
