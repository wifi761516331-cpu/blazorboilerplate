using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions.Caching;
using BlazorBoilerplate.ModuleRuntime.Caching;
using Xunit;

namespace BlazorBoilerplate.Clustering.Tests;

public sealed class ClusterCacheInvalidationTests
{
    [Fact]
    public void Remove_RemoveByPrefix_And_Clear_Should_Broadcast_To_Peer_Replica_Without_Echo_Loop()
    {
        var hub = new InProcessPubSubHub();
        var busA = new SimulatedClusterBus(hub, "pod-a");
        var busB = new SimulatedClusterBus(hub, "pod-b");

        using var memA = new MemoryCache(new MemoryCacheOptions());
        using var memB = new MemoryCache(new MemoryCacheOptions());
        var opts = Options.Create(new CacheManagerOptions { Enabled = true, DefaultExpiration = TimeSpan.FromMinutes(5) });

        using var cacheA = new MemoryCacheManager(memA, opts, NullLogger<MemoryCacheManager>.Instance, busA);
        using var cacheB = new MemoryCacheManager(memB, opts, NullLogger<MemoryCacheManager>.Instance, busB);

        // 1. 显式 Set 覆盖写入应保留本副本新值，并让其他副本旧值失效
        cacheB.Set("settings:site.title", "v1");
        var beforeOverwrite = hub.PublishedCount;
        cacheA.Set("settings:site.title", "v2");

        Assert.True(cacheA.TryGet<string>("settings:site.title", out var vA) && vA == "v2");
        Assert.False(cacheB.TryGet<string>("settings:site.title", out _));
        Assert.Equal(beforeOverwrite + 1, hub.PublishedCount);

        // 2. 单键失效广播
        cacheB.Set("settings:site.title", "v2");
        var beforeRemove = hub.PublishedCount;
        cacheA.Remove("settings:site.title");

        Assert.False(cacheA.TryGet<string>("settings:site.title", out _));
        Assert.False(cacheB.TryGet<string>("settings:site.title", out _));
        Assert.Equal(beforeRemove + 1, hub.PublishedCount);

        // 3. 按前缀批量失效广播（只广播 1 次，不产生 N+1 风暴）
        cacheA.Set("roles:admin", "r1");
        cacheA.Set("roles:user", "r2");
        cacheB.Set("roles:admin", "r1");
        cacheB.Set("roles:user", "r2");
        cacheB.Set("menus:sidebar", "m1");
        var beforePrefix = hub.PublishedCount;

        cacheA.RemoveByPrefix("roles:");

        Assert.False(cacheB.TryGet<string>("roles:admin", out _));
        Assert.False(cacheB.TryGet<string>("roles:user", out _));
        Assert.True(cacheB.TryGet<string>("menus:sidebar", out var menu) && menu == "m1");
        Assert.Equal(beforePrefix + 1, hub.PublishedCount);

        // 4. 全量清空广播
        var beforeClear = hub.PublishedCount;
        cacheA.Clear();
        Assert.False(cacheB.TryGet<string>("menus:sidebar", out _));
        Assert.Equal(beforeClear + 1, hub.PublishedCount);
    }

    private sealed class InProcessPubSubHub
    {
        private readonly ConcurrentBag<Action<CacheInvalidationMessage>> _subscribers = [];
        public int PublishedCount;

        public void Publish(CacheInvalidationMessage message)
        {
            Interlocked.Increment(ref PublishedCount);
            foreach (var sub in _subscribers)
                sub(message);
        }

        public void Subscribe(Action<CacheInvalidationMessage> handler) => _subscribers.Add(handler);
    }

    private sealed class SimulatedClusterBus(InProcessPubSubHub hub, string instanceId) : ICacheInvalidationBus
    {
        public bool IsEnabled => true;
        public string InstanceId => instanceId;

        public void PublishRemove(string key) =>
            hub.Publish(new CacheInvalidationMessage(CacheInvalidationKind.Key, key, InstanceId));

        public void PublishRemoveByPrefix(string prefix) =>
            hub.Publish(new CacheInvalidationMessage(CacheInvalidationKind.Prefix, prefix, InstanceId));

        public void PublishClear() =>
            hub.Publish(new CacheInvalidationMessage(CacheInvalidationKind.Clear, null, InstanceId));

        public IDisposable Subscribe(Action<CacheInvalidationMessage> onInvalidation)
        {
            hub.Subscribe(msg =>
            {
                if (!string.Equals(msg.SenderInstanceId, InstanceId, StringComparison.Ordinal))
                    onInvalidation(msg);
            });
            return new DummyDisposable();
        }

        private sealed class DummyDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }
}
