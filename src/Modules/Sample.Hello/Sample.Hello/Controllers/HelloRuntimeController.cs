using Microsoft.AspNetCore.Mvc;
using BlazorBoilerplate.Abstractions;

namespace Sample.Hello.Controllers;

/// <summary>
/// 模块通过 IRouteProvider 贡献的全局路由所对应的控制器（nopCommerce 范式：
/// RouteProvider 用 MapControllerRoute 约定路由映射，控制器不用 [ApiController]，
/// Priority 排序才有覆盖意义）。
/// </summary>
public sealed class HelloRuntimeController : ControllerBase
{
    /// <summary>模块运行时信息：由 RouteProvider 映射到 /api/hello/runtime。</summary>
    [RequirePermission("hello.greet")]
    public IActionResult Runtime() => Ok(new
    {
        module = "Sample.Hello",
        route = "/api/hello/runtime",
        source = "IRouteProvider + MapControllerRoute",
        timeUtc = DateTime.UtcNow
    });
}
