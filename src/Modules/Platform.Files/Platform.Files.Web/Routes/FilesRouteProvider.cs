using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Files.Web.Routes;

/// <summary>
/// 文件模块路由提供者（nopCommerce IRouteProvider 范式）：
/// /files 为 Razor 组件页，由 AdditionalAssemblies 自动注册端点；
/// 本模块自己声明页面路由的权限要求，宿主据此统一守卫。
/// </summary>
public sealed class FilesRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/files", "Files.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 文件页路由由 @page 指令贡献；保留给后续需要的全局端点。
    }
}
