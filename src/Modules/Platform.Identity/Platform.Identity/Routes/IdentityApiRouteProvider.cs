using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Identity.Routes;

/// <summary>
/// 身份模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由（不用 Minimal API / attribute routing），
/// Priority 取默认 0；其它模块可用正数 Priority 注册同名路由来覆盖本模块的路由。
/// 同一 pattern 的 GET/POST、PUT/DELETE 各注册一条（动词约束区分动作）；
/// 精确路由（password）在前，参数路由在后。
/// </summary>
public sealed class IdentityApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        // Auth
        endpoints.MapControllerRoute(
            name: "identity_auth_login",
            pattern: "api/auth/login",
            defaults: new { controller = "Auth", action = "Login" });
        endpoints.MapControllerRoute(
            name: "identity_auth_refresh",
            pattern: "api/auth/refresh",
            defaults: new { controller = "Auth", action = "Refresh" });

        // Users
        endpoints.MapControllerRoute(
            name: "identity_users_config",
            pattern: "api/users/config",
            defaults: new { controller = "Users", action = "Config" });
        endpoints.MapControllerRoute(
            name: "identity_users_list",
            pattern: "api/users",
            defaults: new { controller = "Users", action = "List" });
        endpoints.MapControllerRoute(
            name: "identity_users_create",
            pattern: "api/users",
            defaults: new { controller = "Users", action = "Create" });
        endpoints.MapControllerRoute(
            name: "identity_users_password",
            pattern: "api/users/{id}/password",
            defaults: new { controller = "Users", action = "ResetPassword" });
        endpoints.MapControllerRoute(
            name: "identity_users_update",
            pattern: "api/users/{id}",
            defaults: new { controller = "Users", action = "Update" });
        endpoints.MapControllerRoute(
            name: "identity_users_delete",
            pattern: "api/users/{id}",
            defaults: new { controller = "Users", action = "Delete" });

        // Roles
        endpoints.MapControllerRoute(
            name: "identity_roles_list",
            pattern: "api/roles",
            defaults: new { controller = "Roles", action = "List" });
        endpoints.MapControllerRoute(
            name: "identity_roles_create",
            pattern: "api/roles",
            defaults: new { controller = "Roles", action = "Create" });
        endpoints.MapControllerRoute(
            name: "identity_roles_update",
            pattern: "api/roles/{id}",
            defaults: new { controller = "Roles", action = "Update" });
        endpoints.MapControllerRoute(
            name: "identity_roles_delete",
            pattern: "api/roles/{id}",
            defaults: new { controller = "Roles", action = "Delete" });

        // Permissions（静态目录）
        endpoints.MapControllerRoute(
            name: "identity_permissions_list",
            pattern: "api/permissions",
            defaults: new { controller = "Permissions", action = "List" });
    }
}
