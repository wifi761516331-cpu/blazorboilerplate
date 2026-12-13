namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 进程内字符串频道事件总线契约（BB IChannelBus 范式）：
/// 消息体始终是字符串（通常为 JSON），发布方与订阅方零类型耦合——
/// 不共享任何 CLR 事件类型，也就无需扫描模块 DLL；模块间"自有契约"
/// 落在频道名 + 载荷 JSON 结构的约定上（谁定义频道，谁解释载荷）。
/// 实现在 BlazorBoilerplate.ModuleRuntime.InMemoryChannelBus。
/// </summary>
public interface IChannelBus
{
    /// <summary>发布消息到频道。保留该频道最后一条消息（retained），新订阅者立即可见。</summary>
    Task PublishAsync(string channel, string message, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按前缀订阅频道（所有以 <paramref name="channelPrefix"/> 开头的频道）。
    /// 订阅建立时立即重放该前缀下全部保留消息（解决发布方先于订阅方启动的顺序问题）。
    /// <paramref name="moduleId"/> 用于模块卸载时按模块批量摘除订阅。
    /// 返回句柄 Dispose 时退订。
    /// </summary>
    Task<IChannelSubscription> SubscribeAsync(string channelPrefix,
        Func<string, string, Task> handler, string? moduleId = null, CancellationToken cancellationToken = default);

    /// <summary>按模块摘除全部订阅（模块卸载路径调用，避免闭包钉住可回收 ALC）。</summary>
    void UnsubscribeModule(string moduleId);
}

/// <summary>频道订阅句柄：Dispose 即退订。</summary>
public interface IChannelSubscription : IAsyncDisposable;
