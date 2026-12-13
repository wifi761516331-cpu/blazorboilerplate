using Microsoft.Extensions.DependencyInjection;
using Platform.Apps.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Apps;

/// <summary>应用中心模块入口：只做 CQRS 注册；模块目录由宿主桥接后注入。</summary>
public sealed class PlatformAppsModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddSmartCqrs(typeof(PlatformAppsModule).Assembly, typeof(OperableAppDto).Assembly);
        services.AddSmartCqrsEntityFramework();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
