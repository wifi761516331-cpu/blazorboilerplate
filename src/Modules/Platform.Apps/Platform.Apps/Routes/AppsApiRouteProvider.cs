using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Apps.Routes;

/// <summary>应用中心 API 路由（全约定路由，nopCommerce IRouteProvider 范式）。</summary>
public sealed class AppsApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "apps_operable",
            pattern: "api/apps/operable",
            defaults: new { controller = "Apps", action = "Operable" });
    }
}
