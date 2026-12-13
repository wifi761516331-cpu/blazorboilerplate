using System.Globalization;

namespace BlazorBoilerplate.Abstractions.Caching;

/// <summary>
/// 缓存键：承载键模板与过期时间，支持按参数格式化生成派生键（nopCommerce CacheKey 范式）。
/// </summary>
public sealed class CacheKey
{
    public CacheKey(string key, TimeSpan? expiration = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("缓存键不能为空", nameof(key));
        Key = key;
        Expiration = expiration;
    }

    public string Key { get; }

    public TimeSpan? Expiration { get; }

    /// <summary>用参数填充键模板中的 {0}/{1} 占位符；无参数时返回自身。</summary>
    public CacheKey Format(params object?[] args)
    {
        if (args.Length == 0)
            return this;

        var values = args.Select(static a => a switch
        {
            null => "null",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => a.ToString()
        }).ToArray();

        return new CacheKey(string.Format(CultureInfo.InvariantCulture, Key, values), Expiration);
    }

    public CacheKey WithExpiration(TimeSpan expiration) => new(Key, expiration);

    public override string ToString() => Key;
}
