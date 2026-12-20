using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Module.Demo.Application;
using Module.Demo.Domain;
using Module.Demo.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.Abstractions.EventBus;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Module.Demo;

/// <summary>
/// 开发示例模块入口（标准模块开发参考模板）：
/// 1) 注册 CQRS 命令/查询 Handler；
/// 2) 注册菜单公告器（自动同步侧边栏菜单，卸载自动移除）；
/// 3) 注册模块独立 DbContext（demo.db）与仓储；
/// 4) 注册 IChannelBus 事件订阅者与启动种子服务。
/// </summary>
public sealed class DemoModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddCqrs(typeof(DemoModule).Assembly, typeof(IDemoDbContext).Assembly);
        services.AddCqrsEntityFramework();

        services.AddHostedService(sp => new ModuleMenuAnnouncer(
            context,
            sp.GetRequiredService<IChannelBus>(),
            sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        services.AddSingleton<Func<DemoDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new DemoDbContext(
                    DbOptionsFactory.Create<DemoDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "demo.db"));
            };
        });
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new DemoDbContext(
                DbOptionsFactory.Create<DemoDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "demo.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<IDemoDbContext>(sp => sp.GetRequiredService<DemoDbContext>());
        services.AddSingleton<DemoEventTracker>();
        services.AddSingleton<DistributedEventDemoStore>();
        services.AddHostedService<DemoSeedHostedService>();
        services.AddHostedService<DemoChannelSubscriber>();
        services.AddHostedService<DemoDistributedEventSubscriber>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动建库与演示种子数据（幂等）。</summary>
public sealed class DemoSeedHostedService(Func<DemoDbContext> dbFactory, ILogger<DemoSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.EnsureSchemaAsync(cancellationToken);

            if (!await db.Items.AnyAsync(cancellationToken))
            {
                db.Items.AddRange(
                    DemoItem.Create("DEMO-001", "独立数据库与 DDD/CQRS 范式", "架构示例", "展示模块独立 demo.db、聚合根校验与自研 IDispatcher 命令查询分离。", 10, true, "system"),
                    DemoItem.Create("DEMO-002", "页面 + 按钮 + 接口全链路 RBAC", "权限示例", "展示 manifest.permissions、RequirePermission 与前端 HasPermission 联动。", 20, true, "system"),
                    DemoItem.Create("DEMO-003", "全站插槽与工作台部件扩展", "插槽示例", "展示 KnownSlots、工作台底部部件、顶栏扩展与运行时启停/排序/可视化预览。", 30, true, "system"),
                    DemoItem.Create("DEMO-004", "多语言、自治样式与地区时区", "前端示例", "展示 localization/*.json 自动同步、/_modules/assets CSS 注入与 L.FormatTime 本地时区转换。", 40, false, "system")
                );
                await db.SaveChangesAsync(cancellationToken);
            }

            logger.LogInformation("[开发示例] 独立数据库 demo.db 已就绪");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("[开发示例] 系统未安装，跳过建库");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>IChannelBus 订阅示例：监听 sf:demo/item-changed 记录事件摘要。</summary>
public sealed class DemoChannelSubscriber(IChannelBus bus, DemoEventTracker tracker, ILogger<DemoChannelSubscriber> logger)
    : IHostedService
{
    private IChannelSubscription? _sub;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _sub = await bus.SubscribeAsync(
            "sf:demo/item-changed",
            (_, payload) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    var root = doc.RootElement;
                    var action = root.TryGetProperty("action", out var a) ? a.GetString() : "event";
                    var code = root.TryGetProperty("code", out var c) ? c.GetString() : "";
                    var actor = root.TryGetProperty("actor", out var u) ? u.GetString() : "";
                    var summary = $"[{action}] {code} by {actor}";
                    tracker.Record(summary);
                    logger.LogInformation("[开发示例] 收到 ChannelBus 事件：{Summary}", summary);
                }
                catch { /* 忽略格式异常 */ }
                return Task.CompletedTask;
            },
            moduleId: "demo",
            cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_sub is not null)
        {
            await _sub.DisposeAsync();
            _sub = null;
        }
    }
}

/// <summary>
/// 分布式事件总线订阅演示：监听文件管理模块经 CAP（PostgreSQL Outbox + Redis Streams）
/// 发布的 files.uploaded 事件，结合 <see cref="IDistributedIdempotencyStore"/> 实现消费端业务幂等去重，
/// 验证跨模块 / 跨 Pod 可靠异步通信。
/// </summary>
public sealed class DemoDistributedEventSubscriber(
    DistributedEventDemoStore store,
    DemoEventTracker tracker,
    ILogger<DemoDistributedEventSubscriber> logger,
    IDistributedEventRouter? router = null,
    IDistributedIdempotencyStore? idempotencyStore = null) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        router?.Subscribe<FileUploadedIntegrationEvent>(
            DistributedEventTopics.FileUploaded,
            moduleId: "demo",
            async (evt, ct) =>
            {
                var idempotencyKey = $"cap:demo:{DistributedEventTopics.FileUploaded}:{evt.FileId}";
                if (idempotencyStore is not null)
                {
                    await idempotencyStore.ExecuteOnceAsync(
                        idempotencyKey,
                        TimeSpan.FromHours(24),
                        _ =>
                        {
                            HandleEvent(evt);
                            return Task.CompletedTask;
                        },
                        ct);
                    return;
                }

                HandleEvent(evt);
            });
        return Task.CompletedTask;
    }

    private void HandleEvent(FileUploadedIntegrationEvent evt)
    {
        store.Record(evt);
        var summary = $"[CAP/files.uploaded] {evt.FileName} ({evt.SourcePod} -> {Environment.MachineName})";
        tracker.Record(summary);
        logger.LogInformation("[开发示例/分布式] 消费到文件上传事件：{FileName} (FileId={FileId}, 发布Pod={SourcePod}, 消费Pod={ConsumerPod})",
            evt.FileName, evt.FileId, evt.SourcePod, Environment.MachineName);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        router?.UnsubscribeModule("demo");
        return Task.CompletedTask;
    }
}

