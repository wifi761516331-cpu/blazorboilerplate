using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Files.Routes;

/// <summary>
/// 文件模块 API 路由提供者（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由，Priority 取默认 0；
/// 精确路由（upload）在 {id} 参数路由之前注册。
/// </summary>
public sealed class FilesApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "files_list",
            pattern: "api/files",
            defaults: new { controller = "Files", action = "List" });

        endpoints.MapControllerRoute(
            name: "files_config",
            pattern: "api/files/config",
            defaults: new { controller = "Files", action = "Config" });

        endpoints.MapControllerRoute(
            name: "files_blob",
            pattern: "api/files/blob/{key}",
            defaults: new { controller = "Files", action = "Blob" });

        endpoints.MapControllerRoute(
            name: "files_upload",
            pattern: "api/files/upload",
            defaults: new { controller = "Files", action = "Upload" });

        endpoints.MapControllerRoute(
            name: "files_download",
            pattern: "api/files/{id}/download",
            defaults: new { controller = "Files", action = "Download" });

        endpoints.MapControllerRoute(
            name: "files_delete",
            pattern: "api/files/{id}",
            defaults: new { controller = "Files", action = "Delete" });
    }
}
