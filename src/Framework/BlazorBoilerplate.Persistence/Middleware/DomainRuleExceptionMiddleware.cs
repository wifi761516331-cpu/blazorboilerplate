using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 业务规则异常转换（BB 同款统一出口）：DomainRuleException → 409 Conflict + JSON 消息。
/// 命令处理器的领域校验（角色名已存在、初始管理员不可禁用等）对客户端表现为
/// 可读的业务错误，而不是 500 堆栈。
/// </summary>
public sealed class DomainRuleExceptionMiddleware(RequestDelegate next, ILogger<DomainRuleExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainRuleException ex)
        {
            logger.LogWarning("业务规则拒绝：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(
                ApiResult.Fail(ex.Message, StatusCodes.Status409Conflict, context.TraceIdentifier));
        }
    }
}
