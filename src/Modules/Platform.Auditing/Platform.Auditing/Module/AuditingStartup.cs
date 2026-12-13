using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Auditing.Infrastructure;
using BlazorBoilerplate.Abstractions;

namespace Platform.Auditing;

/// <summary>
/// 审计模块启动装配点（IModuleStartup 范式）：
/// 经 Configure 把 <see cref="AuditRequestMiddleware"/> 注册到宿主全局管道 ——
/// 全站 API 写操作自动落审计事件，其它模块零代码接入、无需经 HTTP 上报。
/// </summary>
public sealed class AuditingStartup : IModuleStartup
{
    // 排在认证之后、终结点之前：中间件读取的 User 身份已就绪
    public int Order => StartupOrders.Late;

    public void Configure(IApplicationBuilder app)
    {
        app.UseMiddleware<AuditRequestMiddleware>();
    }
}
