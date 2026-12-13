using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Abstractions.Caching;
using BlazorBoilerplate.ModuleRuntime.Caching;
using Xunit;

namespace BlazorBoilerplate.Core.Tests;

/// <summary>缓存层：缓存命中、并发合并、前缀失效、请求级缓存。</summary>
public class CacheTests
{
    private static ISmartCache CreateCache()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSmartCaching();
        return services.BuildServiceProvider().GetRequiredService<ISmartCache>();
    }

    [Fact]
    public void CacheKey_Format_PreservesExpiration()
    {
        var key = new CacheKey("menus:sidebar:{0}:{1}", TimeSpan.FromSeconds(30))
            .Format("admin-sidebar", 7);

        Assert.Equal("menus:sidebar:admin-sidebar:7", key.Key);
        Assert.Equal(TimeSpan.FromSeconds(30), key.Expiration);
    }

    [Fact]
    public void GetOrCreate_CachesValue()
    {
        var cache = CreateCache();
        var calls = 0;

        var first = cache.GetOrCreate("demo:cached", () => { calls++; return "value"; });
        var second = cache.GetOrCreate("demo:cached", () => { calls++; return "other"; });

        Assert.Equal("value", first);
        Assert.Equal("value", second);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GetOrCreateAsync_DeduplicatesConcurrentLoads()
    {
        var cache = CreateCache();
        var calls = 0;

        var tasks = Enumerable.Range(0, 8).Select(_ => cache.GetOrCreateAsync(
            "settings:value:concurrent",
            async _ =>
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(30);
                return 42;
            })).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, value => Assert.Equal(42, value));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void RemoveByPrefix_InvalidatesOnlyMatchingGroup()
    {
        var cache = CreateCache();
        cache.Set("settings:value:a", "a");
        cache.Set("settings:value:b", "b");
        cache.Set("menus:sidebar:admin", "menu");

        cache.RemoveByPrefix("settings");

        Assert.Null(cache.Get<string>("settings:value:a"));
        Assert.Null(cache.Get<string>("settings:value:b"));
        Assert.Equal("menu", cache.Get<string>("menus:sidebar:admin"));
    }

    [Fact]
    public void Clear_RemovesAllKeys()
    {
        var cache = CreateCache();
        cache.Set("a:1", "1");
        cache.Set("b:1", "2");

        cache.Clear();

        Assert.Empty(cache.Keys());
        Assert.Null(cache.Get<string>("a:1"));
        Assert.Null(cache.Get<string>("b:1"));
    }

    [Fact]
    public void PerRequestCache_UsesHttpContextItems()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        IPerRequestCache cache = new PerRequestCache(accessor);
        var calls = 0;

        Assert.Equal(7, cache.GetOrAdd("menuTree", () => { calls++; return 7; }));
        Assert.Equal(7, cache.GetOrAdd("menuTree", () => { calls++; return 9; }));
        Assert.Equal(1, calls);

        accessor.HttpContext = new DefaultHttpContext();
        Assert.Equal(9, cache.GetOrAdd("menuTree", () => 9));
    }
}
