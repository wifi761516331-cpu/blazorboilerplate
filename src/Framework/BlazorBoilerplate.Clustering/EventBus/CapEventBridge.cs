using DotNetCore.CAP;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.EventBus;

namespace BlazorBoilerplate.Clustering.EventBus;

/// <summary>
/// CAP 订阅桥接器：接收经 Redis Streams 投递的分布式消息，转交 <see cref="IDistributedEventRouter"/>
/// 分发给已加载的动态模块（模块本身无需依赖 DotNetCore.CAP）。
/// </summary>
public sealed class CapEventBridge(
    IDistributedEventRouter router,
    ILogger<CapEventBridge> logger) : ICapSubscribe
{
    [CapSubscribe(DistributedEventTopics.FileUploaded)]
    public async Task OnFileUploadedAsync(string payloadJson, CancellationToken ct)
    {
        logger.LogInformation("[EventBus/CAP] 收到分布式事件 {Topic}（消费 Pod={Pod}）",
            DistributedEventTopics.FileUploaded, Environment.MachineName);
        await router.DispatchAsync(DistributedEventTopics.FileUploaded, payloadJson, ct);
    }
}
