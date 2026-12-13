using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Settings.Web.Routes;

/// <summary>
/// 系统设置模块路由提供者：/settings 为 Razor 组件页（@page 自动注册端点），
/// 本模块声明其权限要求，宿主据此做页面守卫。
/// </summary>
public sealed class SettingsRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/settings", "Platform.Settings.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 设置页由 @page 指令贡献；无额外全局端点。
    }
}
