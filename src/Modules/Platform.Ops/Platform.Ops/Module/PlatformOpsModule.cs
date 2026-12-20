using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace Platform.Ops;

/// <summary>运维监控模块入口：注册菜单公告器（自动同步集群拓扑 / 事件总线 / 链路追踪菜单与权限）。</summary>
public sealed class PlatformOpsModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 使用 AddSingleton<IHostedService> 而非 AddHostedService(factory)：
        // 后者内部走 TryAddEnumerable，若多个模块共享同一 ModuleMenuAnnouncer 实现类会被去重丢弃。
        services.AddSingleton<IHostedService>(sp => new ModuleMenuAnnouncer(
            context,
            sp.GetRequiredService<IChannelBus>(),
            sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>(),
            sp.GetService<IHostApplicationLifetime>()));
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
