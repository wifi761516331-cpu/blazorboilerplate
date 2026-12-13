using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Tasks.Routes;

/// <summary>
/// 定时任务模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0；
/// 精确路由（toggle / run）在 {id} 参数路由之前注册。
/// </summary>
public sealed class TasksApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "tasks_list",
            pattern: "api/tasks",
            defaults: new { controller = "Tasks", action = "List" });
        endpoints.MapControllerRoute(
            name: "tasks_create",
            pattern: "api/tasks",
            defaults: new { controller = "Tasks", action = "Create" });
        endpoints.MapControllerRoute(
            name: "tasks_config",
            pattern: "api/tasks/config",
            defaults: new { controller = "Tasks", action = "Config" });
        endpoints.MapControllerRoute(
            name: "tasks_jobs",
            pattern: "api/tasks/jobs",
            defaults: new { controller = "Tasks", action = "Jobs" });
        endpoints.MapControllerRoute(
            name: "tasks_cron_preview",
            pattern: "api/tasks/cron-preview",
            defaults: new { controller = "Tasks", action = "CronPreview" });
        endpoints.MapControllerRoute(
            name: "tasks_toggle",
            pattern: "api/tasks/{id}/toggle",
            defaults: new { controller = "Tasks", action = "Toggle" });
        endpoints.MapControllerRoute(
            name: "tasks_run",
            pattern: "api/tasks/{id}/run",
            defaults: new { controller = "Tasks", action = "Run" });
        endpoints.MapControllerRoute(
            name: "tasks_update",
            pattern: "api/tasks/{id}",
            defaults: new { controller = "Tasks", action = "Update" });
        endpoints.MapControllerRoute(
            name: "tasks_delete",
            pattern: "api/tasks/{id}",
            defaults: new { controller = "Tasks", action = "Delete" });

        // 执行历史（append-only）
        endpoints.MapControllerRoute(
            name: "tasks_runs_list",
            pattern: "api/task-runs",
            defaults: new { controller = "TaskRuns", action = "List" });
    }
}
