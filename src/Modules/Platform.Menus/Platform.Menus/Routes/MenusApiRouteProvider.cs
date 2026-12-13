using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Menus.Routes;

/// <summary>
/// 菜单模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0。
/// 注意：{menuId}/{id} 精确段要在 pattern 内位置固定，无通配兜底（Fallback 由宿主统一负责）。
/// </summary>
public sealed class MenusApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // ---------- 菜单集 ----------
        endpoints.MapControllerRoute(
            name: "menus_list",
            pattern: "api/menus",
            defaults: new { controller = "Menus", action = "List" });

        endpoints.MapControllerRoute(
            name: "menus_get",
            pattern: "api/menus/{id:guid}",
            defaults: new { controller = "Menus", action = "Get" });

        endpoints.MapControllerRoute(
            name: "menus_create",
            pattern: "api/menus/create",
            defaults: new { controller = "Menus", action = "Create" });

        endpoints.MapControllerRoute(
            name: "menus_update",
            pattern: "api/menus/update/{id}",
            defaults: new { controller = "Menus", action = "Update" });

        endpoints.MapControllerRoute(
            name: "menus_delete",
            pattern: "api/menus/delete/{id}",
            defaults: new { controller = "Menus", action = "Delete" });

        // ---------- 菜单项 ----------
        endpoints.MapControllerRoute(
            name: "menus_items_list",
            pattern: "api/menus/{menuId}/items",
            defaults: new { controller = "Menus", action = "ListItems" });

        endpoints.MapControllerRoute(
            name: "menus_items_create",
            pattern: "api/menus/{menuId}/items/create",
            defaults: new { controller = "Menus", action = "CreateItem" });

        endpoints.MapControllerRoute(
            name: "menus_items_update",
            pattern: "api/menus/{menuId}/items/{id}/update",
            defaults: new { controller = "Menus", action = "UpdateItem" });

        endpoints.MapControllerRoute(
            name: "menus_items_delete",
            pattern: "api/menus/{menuId}/items/{id}/delete",
            defaults: new { controller = "Menus", action = "DeleteItem" });

        endpoints.MapControllerRoute(
            name: "menus_items_move",
            pattern: "api/menus/{menuId}/items/{id}/move",
            defaults: new { controller = "Menus", action = "MoveItem" });

        // ---------- 侧边栏（渲染端，仅登录校验） ----------
        endpoints.MapControllerRoute(
            name: "menus_sidebar_items",
            pattern: "api/menus/sidebar/{systemName}",
            defaults: new { controller = "MenusSidebar", action = "Items" });
    }
}
