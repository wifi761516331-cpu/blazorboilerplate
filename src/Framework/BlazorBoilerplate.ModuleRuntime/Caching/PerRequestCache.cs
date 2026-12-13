using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.ModuleRuntime.Caching;

/// <summary>基于 HttpContext.Items 的请求级缓存，请求结束自动释放。</summary>
public sealed class PerRequestCache(IHttpContextAccessor accessor) : IPerRequestCache
{
    private IDictionary<object, object?> Items =>
        accessor.HttpContext?.Items ?? throw new InvalidOperationException("请求级缓存只能在 HTTP 请求上下文中使用");

    public T GetOrAdd<T>(string key, Func<T> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(factory);

        if (Items.TryGetValue(key, out var existing) && existing is T typed)
            return typed;

        var value = factory();
        Items[key] = value;
        return value;
    }

    public bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        value = default!;
        if (Items.TryGetValue(key, out var existing) && existing is T typed)
        {
            value = typed;
            return true;
        }
        return false;
    }

    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Items[key] = value;
    }

    public void Remove(string key) => Items.Remove(key);

    public void Clear() => Items.Clear();
}
