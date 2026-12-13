using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Auditing.Routes;

/// <summary>
/// 审计模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0。
/// 同一 pattern 的 GET/POST/DELETE 各注册一条（动词约束区分动作）。
/// </summary>
public sealed class AuditingApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "auditing_logs_list",
            pattern: "api/audit/logs",
            defaults: new { controller = "AuditLogs", action = "List" });

        endpoints.MapControllerRoute(
            name: "auditing_logs_create",
            pattern: "api/audit/logs",
            defaults: new { controller = "AuditLogs", action = "Create" });

        endpoints.MapControllerRoute(
            name: "auditing_logs_clear",
            pattern: "api/audit/logs",
            defaults: new { controller = "AuditLogs", action = "Clear" });
    }
}
