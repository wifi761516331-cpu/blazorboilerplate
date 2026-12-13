using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Routes;

/// <summary>
/// 宿主内建页面的路由提供者：与模块使用同一套 IRouteProvider 范式声明页面权限，
/// 宿主自身也不再有硬编码的路径 → 权限码映射（Menu 与守卫读同一份声明）。
/// Priority 取 nopCommerce 约定的 0（宿主默认基准），插件可用正数覆盖。
/// </summary>
public sealed class HostRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/modules", "Modules.Manage")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 宿主页面由 @page 指令贡献。
    }
}
