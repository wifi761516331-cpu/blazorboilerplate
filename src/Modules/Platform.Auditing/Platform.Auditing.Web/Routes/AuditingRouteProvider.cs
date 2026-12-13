using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Auditing.Web.Routes;

/// <summary>
/// 审计模块路由提供者（nopCommerce IRouteProvider 范式）：
/// /audit 为 Razor 组件页，由 AdditionalAssemblies 自动注册端点；
/// 本模块自己声明页面路由的权限要求，宿主据此统一守卫。
/// </summary>
public sealed class AuditingRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/audit", "Auditing.Logs.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 审计页路由由 @page 指令贡献；保留给后续需要的全局端点。
    }
}
