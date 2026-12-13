using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 进程内字符串频道总线（BB ChannelBus 的进程内精简版）：
/// <para>消息体始终是字符串（通常 JSON），不传递 CLR 对象，不会钉住模块 ALC。</para>
/// <para>保留消息（retained）：每频道记住最后一条消息，订阅建立时按频道名字典序重放该前缀下的
/// 全部保留消息——发布方（模块公告器）与订阅方的启动顺序不再敏感。</para>
/// <para>分发：按频道前缀匹配订阅者，串行 await；单个处理器异常记日志、不重抛。</para>
/// <para>退订：订阅句柄 Dispose 即退订；订阅方（模块）停机时必须退订，
/// 否则订阅闭包会钉住模块程序集（与 BB EventBus 的 UnsubscribeModule 同语义）。</para>
/// </summary>
public sealed class InMemoryChannelBus(ILogger<InMemoryChannelBus> logger) : IChannelBus
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _retained = new(StringComparer.Ordinal);
    private readonly List<Subscription> _subscriptions = [];

    public async Task PublishAsync(string channel, string message, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);

        Subscription[] targets;
        lock (_gate)
        {
            // 保留消息：每频道记住最后一条（同一模块的 upsert/remove 各占独立频道，互不覆盖）
            _retained[channel] = message;
            targets = [.. _subscriptions.Where(s => channel.StartsWith(s.Prefix, StringComparison.Ordinal))];
        }

        foreach (var subscription in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await subscription.Handler(channel, message).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "频道 {Channel} 的订阅处理器执行失败，继续分发其余订阅者", channel);
            }
        }
    }

    public async Task<IChannelSubscription> SubscribeAsync(string channelPrefix,
        Func<string, string, Task> handler, string? moduleId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelPrefix);
        ArgumentNullException.ThrowIfNull(handler);

        var subscription = new Subscription(this, channelPrefix, handler, moduleId);
        (string, string)[] replay;
        lock (_gate)
        {
            _subscriptions.Add(subscription);
            replay = [.. _retained.Where(kv => kv.Key.StartsWith(channelPrefix, StringComparison.Ordinal))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => (kv.Key, kv.Value))];
        }

        foreach (var (channel, message) in replay)
        {
            try
            {
                await handler(channel, message).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "频道 {Channel} 保留消息重放失败，继续重放其余消息", channel);
            }
        }

        return subscription;
    }

    public void UnsubscribeModule(string moduleId)
    {
        lock (_gate)
        {
            _subscriptions.RemoveAll(s => string.Equals(s.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    private sealed class Subscription(InMemoryChannelBus bus, string prefix,
        Func<string, string, Task> handler, string? moduleId = null) : IChannelSubscription
    {
        public string? ModuleId { get; } = moduleId;
        public string Prefix { get; } = prefix;
        public Func<string, string, Task> Handler { get; } = handler;

        public ValueTask DisposeAsync()
        {
            bus.Remove(this);
            return ValueTask.CompletedTask;
        }
    }
}
