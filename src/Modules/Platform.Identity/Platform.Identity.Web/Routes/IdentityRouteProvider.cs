using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Identity.Web.Routes;

/// <summary>
/// 身份模块路由提供者（nopCommerce IRouteProvider 范式）：
/// /users /roles 为 Razor 组件页，由 AdditionalAssemblies 自动注册端点；
/// 本模块自己声明这两条页面路由的权限要求，宿主据此统一守卫，不再硬编码路径。
/// </summary>
public sealed class IdentityRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/users", "Identity.Users.Read"),
        new("/roles", "Identity.Roles.Read"),
        new("/organizations", "Identity.Organizations.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 身份模块页面路由由 @page 指令贡献；此处保留给后续需要的全局端点。
    }
}
