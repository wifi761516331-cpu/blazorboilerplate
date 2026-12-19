using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace Platform.Localization.Infrastructure;

/// <summary>
/// 多语言频道订阅器（对齐 Platform.Menus 的 MenusChannelSubscriber / BB 字符串频道范式）：
/// 订阅 <c>sf:localization/</c> 前缀频道，接收各模块通过事件总线发布的本地化词典载荷
/// （<c>sf:localization/upsert/{moduleId}</c> 与 <c>sf:localization/remove/{moduleId}</c>），
/// 发布方与订阅方零类型耦合、不依赖模块启动顺序（总线自动重放保留消息）。
/// </summary>
public sealed class LocalizationChannelSubscriber(
    IChannelBus bus,
    Func<LocalizationDbContext> dbFactory,
    IHostEnvironment hostEnv,
    IConfiguration configuration,
    ILogger<LocalizationChannelSubscriber> logger) : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string UpsertPrefix = "sf:localization/upsert/";
    private const string RemovePrefix = "sf:localization/remove/";

    private IChannelSubscription? _subscription;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.EnsureSeededAsync(hostEnv, configuration, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("多语言库初始化跳过（系统未安装时属正常）：{Message}", ex.Message);
        }

        // 订阅时总线自动重放保留消息——各模块无论先于还是晚于本订阅者启动，词典载荷都不会丢
        _subscription = await bus.SubscribeAsync(
            "sf:localization/",
            (channel, message) => HandleAsync(channel, message, CancellationToken.None),
            moduleId: "localization",
            cancellationToken);
    }

    private async Task HandleAsync(string channel, string message, CancellationToken ct)
    {
        try
        {
            if (channel.StartsWith(UpsertPrefix, StringComparison.Ordinal))
            {
                var moduleId = channel[UpsertPrefix.Length..];
                if (string.IsNullOrWhiteSpace(message)) return;

                var bundles = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(message, JsonOptions);
                if (bundles is null || bundles.Count == 0) return;

                await using var db = dbFactory();
                var synced = await db.SyncModuleResourcesAsync(moduleId, bundles, ct);
                logger.LogInformation("模块 {ModuleId} 多语言词条已同步（{Cultures} 种语言，变更 {Count} 项）",
                    moduleId, bundles.Count, synced);
            }
            else if (channel.StartsWith(RemovePrefix, StringComparison.Ordinal))
            {
                var moduleId = channel[RemovePrefix.Length..];
                await using var db = dbFactory();
                var removed = await db.RemoveModuleResourcesAsync(moduleId, ct);
                logger.LogInformation("模块 {ModuleId} 多语言词条已清理（移除 {Count} 项）", moduleId, removed);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "多语言频道 {Channel} 载荷处理失败", channel);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_subscription is not null)
            await _subscription.DisposeAsync();
    }
}

