using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OData;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 全局异常统一转换出口：将领域异常、参数校验、OData 语法错误、并发冲突及未处理异常
/// 统一转换为 <see cref="ApiResult"/> 信封，避免向客户端泄露原始 500 堆栈。
/// </summary>
public sealed class DomainRuleExceptionMiddleware(
    RequestDelegate next,
    ILogger<DomainRuleExceptionMiddleware> logger,
    IHostEnvironment? env = null)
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
            await WriteErrorAsync(context, StatusCodes.Status409Conflict, ex.Message);
        }
        catch (CqrsValidationException ex)
        {
            logger.LogWarning("请求校验失败：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            await WriteValidationErrorAsync(context, ex.Message, ex.Errors);
        }
        catch (ValidationException ex)
        {
            logger.LogWarning("数据注解校验失败：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, ex.Message);
        }
        catch (ODataException ex)
        {
            logger.LogWarning("OData 查询语法无效：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, $"查询参数无效：{ex.Message}");
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning("资源未找到：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            await WriteErrorAsync(context, StatusCodes.Status404NotFound, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning("未授权访问：{Message}（{Method} {Path}）",
                ex.Message, context.Request.Method, context.Request.Path);
            await WriteErrorAsync(context, StatusCodes.Status401Unauthorized,
                string.IsNullOrWhiteSpace(ex.Message) ? "未授权访问" : ex.Message);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "数据库并发写入冲突（{Method} {Path}）",
                context.Request.Method, context.Request.Path);
            await WriteErrorAsync(context, StatusCodes.Status409Conflict, "数据已被其他用户修改，请刷新后重试");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug("客户端主动取消请求（{Method} {Path}）",
                context.Request.Method, context.Request.Path);
            if (!context.Response.HasStarted)
                context.Response.StatusCode = 499;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "未处理异常（{Method} {Path}，TraceId={TraceId}）",
                context.Request.Method, context.Request.Path, context.TraceIdentifier);
            var message = env?.IsDevelopment() == true
                ? ex.Message
                : "服务器内部错误，请稍后重试";
            await WriteErrorAsync(context, StatusCodes.Status500InternalServerError, message);
        }
    }

    private static async Task WriteErrorAsync(HttpContext context, int statusCode, string message)
    {
        if (context.Response.HasStarted)
            return;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(
            ApiResult.Fail(message, statusCode, context.TraceIdentifier));
    }

    private static async Task WriteValidationErrorAsync(
        HttpContext context, string message, IReadOnlyDictionary<string, string[]> errors)
    {
        if (context.Response.HasStarted)
            return;

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            code = StatusCodes.Status400BadRequest,
            message,
            traceId = context.TraceIdentifier,
            errors
        });
    }
}
