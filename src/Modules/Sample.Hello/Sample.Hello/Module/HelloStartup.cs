using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sample.Hello.Application;
using Sample.Hello.Infrastructure;
using BlazorBoilerplate.Abstractions;

namespace Sample.Hello;

/// <summary>
/// 示例模块启动装配点（nopCommerce IStartup / cogo-platform IBoilerplateStartup 范式）：
/// 模块自治注册服务与中间件，宿主无需改动一行代码。
/// <para>ConfigureServices 注册模块私有服务；Configure 给 /api/hello/* 响应加模块标记头，
/// 证明模块中间件已在宿主管文中生效。</para>
/// </summary>
public sealed class HelloStartup : IModuleStartup
{
    // 排在认证之后、终结点之前（StartupOrders.Late = 1000）
    public int Order => StartupOrders.Late;

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<GreetingService>();
        services.AddSingleton<IGreetingService>(sp => sp.GetRequiredService<GreetingService>());
    }

    public void Configure(IApplicationBuilder app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/hello"))
                context.Response.Headers["X-Hello-Module"] = "Sample.Hello/1.0";
            await next(context);
        });
    }
}
