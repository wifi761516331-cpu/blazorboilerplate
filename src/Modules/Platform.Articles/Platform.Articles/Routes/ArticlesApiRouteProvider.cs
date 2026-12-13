using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Platform.Articles.Routes;

/// <summary>科技资讯 API 路由（全约定路由，nopCommerce IRouteProvider 范式）。</summary>
public sealed class ArticlesApiRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "articles_news_list",
            pattern: "api/articles/news",
            defaults: new { controller = "Articles", action = "News" });
        endpoints.MapControllerRoute(
            name: "articles_news_refresh",
            pattern: "api/articles/news/refresh",
            defaults: new { controller = "Articles", action = "Refresh" });
    }
}
