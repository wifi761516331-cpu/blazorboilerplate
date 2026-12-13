using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 模块启动装配点（nopCommerce IStartup / cogo-platform IBoilerplateStartup 范式）：
/// 模块实现本接口即可自治「服务注册」与「HTTP 中间件配置」，宿主按 Order 升序统一调度，
/// 无需在宿主 Program.cs 里为模块写任何一行代码。
/// <para>
/// 与 <see cref="IModule"/> 的分工：IModule 管生命周期（Start/Stop/Unload），
/// IModuleStartup 管装配（ConfigureServices/Configure）。一个模块可只实现其一，也可两者都实现；
/// 两者可在同一个类上，也可分开。ConfigureServices 在容器构建前调用，Configure 在请求管道构建时调用。
/// </para>
/// </summary>
public interface IModuleStartup
{
    /// <summary>注册模块服务（宿主容器构建前调用，与 IModule.ConfigureServices 等价，按 Order 排序执行）。</summary>
    void ConfigureServices(IServiceCollection services, IConfiguration configuration) { }

    /// <summary>配置模块 HTTP 中间件（宿主管道构建阶段调用，按 Order 升序执行）。</summary>
    void Configure(IApplicationBuilder app) { }

    /// <summary>装配顺序（越小越先）。用 <see cref="StartupOrders"/> 常量对齐宿主的固定插入点。</summary>
    int Order => StartupOrders.Default;
}
