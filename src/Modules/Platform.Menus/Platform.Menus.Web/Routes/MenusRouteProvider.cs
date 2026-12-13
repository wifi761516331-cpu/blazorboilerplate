using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Menus.Web.Routes;

/// <summary>
/// 菜单模块路由提供者（nopCommerce IRouteProvider 范式）：
/// /menus（列表）与 /menus/{id}（编辑）为 Razor 组件页（@page 自动注册端点）；
/// 声明 /menus 一次权限规则，宿主逐段回退匹配覆盖其子页。
/// </summary>
public sealed class MenusRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/menus", "Menus.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 菜单页路由由 @page 指令贡献；保留给后续需要的全局端点。
    }
}
