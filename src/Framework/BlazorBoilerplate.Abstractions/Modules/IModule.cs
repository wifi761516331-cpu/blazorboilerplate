using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 模块入口接口。宿主在模块加载时调用 ConfigureServices 注册服务与控制器程序集，
/// 启动后调用 StartAsync，卸载前依次调用五段停机。
/// </summary>
public interface IModule
{
    /// <summary>注册模块服务。启动期加载：注册进宿主容器；运行期动态加载：B1 仅供记录（动态 DI 在 B2 补齐）。</summary>
    void ConfigureServices(IServiceCollection services, IModuleContext context);

    /// <summary>模块启动（宿主已就绪）。</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>第一阶段停机：拒绝新请求。</summary>
    Task StopAcceptingAsync(CancellationToken cancellationToken = default);

    /// <summary>第二阶段停机：排空在途工作（Drain），超时由宿主控制。</summary>
    Task DrainAsync(CancellationToken cancellationToken = default);

    /// <summary>第三阶段停机：释放资源。</summary>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>最终释放（ALC 卸载前调用）。</summary>
    ValueTask DisposeAsync();
}

/// <summary>模块运行上下文：模块获取自身信息与宿主服务的唯一入口。</summary>
public interface IModuleContext
{
    /// <summary>模块清单。</summary>
    ModuleManifest Manifest { get; }

    /// <summary>模块包目录（含 manifest.json 的目录）。</summary>
    string ModuleDirectory { get; }

    /// <summary>宿主服务提供器（只读访问宿主能力）。</summary>
    IServiceProvider HostServices { get; }
}

/// <summary>Provider 扩展点标记（Smartstore 模式）：策略型可插拔实现，B4 起配套 ProviderManager。</summary>
public interface IProvider
{
}

/// <summary>可配置 Provider：模块自带后台配置页（B4 接入 Blazor 路由）。</summary>
public interface IConfigurable
{
    /// <summary>配置页路由（如 "/modules/hello/settings"）。</summary>
    string ConfigurationRoute { get; }
}
