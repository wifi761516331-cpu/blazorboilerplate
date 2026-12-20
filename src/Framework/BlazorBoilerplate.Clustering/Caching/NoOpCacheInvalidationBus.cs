using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.Clustering.Caching;

/// <summary>单机模式缓存失效总线空实现（零开销降级）。</summary>
public sealed class NoOpCacheInvalidationBus : ICacheInvalidationBus
{
    private static readonly IDisposable EmptySubscription = new NoOpDisposable();

    public bool IsEnabled => false;

    public string InstanceId { get; } = $"local-{Environment.ProcessId}";

    public void PublishRemove(string key) { }

    public void PublishRemoveByPrefix(string prefix) { }

    public void PublishClear() { }

    public IDisposable Subscribe(Action<CacheInvalidationMessage> onInvalidation) => EmptySubscription;

    private sealed class NoOpDisposable : IDisposable
    {
        public void Dispose() { }
    }
}
