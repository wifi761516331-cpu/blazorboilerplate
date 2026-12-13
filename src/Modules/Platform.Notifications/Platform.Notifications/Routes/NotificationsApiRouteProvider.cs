using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Notifications.Routes;

/// <summary>
/// 通知模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0；
/// 精确路由（read-all、channels）在 {id} 参数路由之前注册。
/// </summary>
public sealed class NotificationsApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // Notifications
        endpoints.MapControllerRoute(
            name: "notifications_list",
            pattern: "api/notifications",
            defaults: new { controller = "Notifications", action = "List" });
        endpoints.MapControllerRoute(
            name: "notifications_create",
            pattern: "api/notifications",
            defaults: new { controller = "Notifications", action = "Create" });
        endpoints.MapControllerRoute(
            name: "notifications_read_all",
            pattern: "api/notifications/read-all",
            defaults: new { controller = "Notifications", action = "MarkAllRead" });
        endpoints.MapControllerRoute(
            name: "notifications_read",
            pattern: "api/notifications/{id}/read",
            defaults: new { controller = "Notifications", action = "MarkRead" });
        endpoints.MapControllerRoute(
            name: "notifications_delete",
            pattern: "api/notifications/{id}",
            defaults: new { controller = "Notifications", action = "Delete" });

        // Channels
        endpoints.MapControllerRoute(
            name: "notifications_channels_list",
            pattern: "api/notifications/channels",
            defaults: new { controller = "Channels", action = "List" });
        endpoints.MapControllerRoute(
            name: "notifications_channels_save",
            pattern: "api/notifications/channels",
            defaults: new { controller = "Channels", action = "Save" });
        endpoints.MapControllerRoute(
            name: "notifications_channels_delete",
            pattern: "api/notifications/channels/{id}",
            defaults: new { controller = "Channels", action = "Delete" });
    }
}
