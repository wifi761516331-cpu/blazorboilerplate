using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Files.Routes;

/// <summary>
/// 场景文件统一读取路由（覆盖级）：截获宿主的 /api/file/{scene}/{**key} 兜底端点，
/// 使访问先经本模块元数据过滤——文件管理里删除的文件即使物理字节残留也不再可见。
/// 模块未加载时本路由无匹配 action 而失效，宿主兜底端点自动恢复（直接读字节）。
/// </summary>
public sealed class FileSceneAccessRouteProvider : IRouteProvider
{
    /// <summary>覆盖级：高于默认，确保压过宿主 FileController 的兜底特性路由。</summary>
    public int Priority => RoutePriorities.Override;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "files_scene_access",
            pattern: "api/file/{scene}/{**key}",
            defaults: new { controller = "Files", action = "Access" });
    }
}
