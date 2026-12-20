using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Ops.Web.Routes;

/// <summary>
/// 运维监控模块路由权限声明：宿主据此强制拦截未登录或缺少对应权限的直接访问。
/// </summary>
public sealed class OpsRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public IEnumerable<PagePermissionRule> PagePermissions =>
    [
        new("/ops/cluster", "Platform.Ops.Cluster.Read"),
        new("/ops/eventbus", "Platform.Ops.EventBus.Read"),
        new("/ops/tracing", "Platform.Ops.Tracing.Read")
    ];

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // 页面由 @page 指令自动贡献
    }
}
