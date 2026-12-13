using Microsoft.AspNetCore.Mvc;
using Sample.Hello.Application;

namespace Sample.Hello.Controllers;

/// <summary>
/// 示例控制器：模块内传统 MVC 控制器（不用 [ApiController]/attribute routing）。
/// 端点由 HelloRouteProvider 用 MapControllerRoute 统一注册 —— 全约定路由才能让
/// IRouteProvider 的 Priority 排序真正决定路由覆盖（对齐 nopCommerce）。
/// GreetingService 由 HelloStartup.ConfigureServices 自治注册，证明模块服务装配生效。
/// </summary>
public sealed class HelloController(IGreetingService greetings) : ControllerBase
{
    public IActionResult Get() => Ok(new
    {
        module = "Sample.Hello",
        message = greetings.Greet("世界"),
        time = DateTimeOffset.Now
    });

    public IActionResult Greet(string name) => Ok(new
    {
        module = "Sample.Hello",
        greeting = greetings.Greet(name)
    });
}
