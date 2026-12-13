using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Projects.Routes;

/// <summary>技能项目 API 路由（全约定路由，nopCommerce IRouteProvider 范式）。</summary>
public sealed class ProjectsApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "projects_skills",
            pattern: "api/projects/skills",
            defaults: new { controller = "Projects", action = "Skills" });

        endpoints.MapControllerRoute(
            name: "projects_skills_downloaded",
            pattern: "api/projects/skills/downloaded",
            defaults: new { controller = "Projects", action = "Downloaded" });

        endpoints.MapControllerRoute(
            name: "projects_skills_library",
            pattern: "api/projects/skills/library",
            defaults: new { controller = "Projects", action = "Library" });

        endpoints.MapControllerRoute(
            name: "projects_skills_download",
            pattern: "api/projects/skills/{slug}/download",
            defaults: new { controller = "Projects", action = "Download" });

        endpoints.MapControllerRoute(
            name: "projects_skills_package",
            pattern: "api/projects/skills/{slug}/package",
            defaults: new { controller = "Projects", action = "Package" });
    }
}
