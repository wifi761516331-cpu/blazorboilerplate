using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Abstractions;

namespace Sample.Hello;

/// <summary>
/// 示例模块入口：演示"模块 = manifest + 入口类 + MVC 控制器"的最小形态。
/// 端点为传统 MVC Controller（非 Minimal API），随模块动态装卸。
/// </summary>
public sealed class HelloModule : IModule
{
    public const string ModuleId = "hello";

    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // B1：本模块无额外服务；动态加载场景下宿主容器已冻结，注册仅在启动期生效。
        // B2 将引入模块级服务提供器解决动态 DI。
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        Console.WriteLine($"[Sample.Hello] 模块已启动（目录：{Environment.CurrentDirectory}）");
        return Task.CompletedTask;
    }

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
