using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Settings.Routes;

/// <summary>
/// 系统设置模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0。
/// </summary>
public sealed class SettingsApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "settings_list",
            pattern: "api/settings",
            defaults: new { controller = "Settings", action = "List" });

        endpoints.MapControllerRoute(
            name: "settings_update",
            pattern: "api/settings/{key}",
            defaults: new { controller = "Settings", action = "Update" });
    }
}
