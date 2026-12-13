using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using BlazorBoilerplate.Abstractions;

namespace Sample.Hello.Routes;

/// <summary>
/// 示例模块贡献的全局路由（nopCommerce IRouteProvider 范式）：
/// 全部用 MapControllerRoute 约定路由（不用 Minimal API / attribute routing），
/// Priority 取默认 0；其它模块可用正数 Priority 注册同名路由来覆盖本模块的路由。
/// 注册顺序：精确路由在前、带 {name} 的通配路由在后，避免 /api/hello/runtime 被当成 name 匹配。
/// </summary>
public sealed class HelloRouteProvider : IRouteProvider
{
    public int Priority => RoutePriorities.Default;

    public void RegisterRoutes(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapControllerRoute(
            name: "hello_runtime",
            pattern: "api/hello/runtime",
            defaults: new { controller = "HelloRuntime", action = "Runtime" });

        endpoints.MapControllerRoute(
            name: "hello_greet",
            pattern: "api/hello/{name}",
            defaults: new { controller = "Hello", action = "Greet" });

        endpoints.MapControllerRoute(
            name: "hello_list",
            pattern: "api/hello",
            defaults: new { controller = "Hello", action = "Get" });
    }
}
