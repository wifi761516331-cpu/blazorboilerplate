using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Module.Demo.Web;

/// <summary>开发示例模块路由与页面级权限守卫声明（供宿主双端自动拦截未授权访问）。</summary>
public sealed class DemoRouteProvider : IRouteProvider
{
    public int Priority => 0;

    public IReadOnlyList<PagePermissionRule> PagePermissions { get; } =
    [
        new("/demo", "Demo.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints) { }
}

