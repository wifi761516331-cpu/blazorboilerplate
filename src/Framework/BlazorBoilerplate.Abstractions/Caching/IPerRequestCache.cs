using System.Diagnostics.CodeAnalysis;

namespace BlazorBoilerplate.Abstractions.Caching;

/// <summary>
/// 请求级缓存（nopCommerce PerRequestCacheManager 范式）：同一请求内重复读取不回源，
/// 请求结束随 HttpContext 释放，无需过期策略。
/// </summary>
public interface IPerRequestCache
{
    T GetOrAdd<T>(string key, Func<T> factory);

    bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value);

    void Set<T>(string key, T value);

    void Remove(string key);

    void Clear();
}
