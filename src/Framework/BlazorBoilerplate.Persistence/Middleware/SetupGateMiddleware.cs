using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 首装引导门槛（BB 同款 423 模式）：未安装时，除白名单外全部端点返回 423 Locked。
/// 白名单：/api/setup/*、/api/system/health、/health*。
/// </summary>
public sealed class SetupGateMiddleware(RequestDelegate next, SetupService setup, ILogger<SetupGateMiddleware> logger)
{
    private static readonly string[] AllowedPrefixes =
    [
        "/api/setup",
        "/api/system/health",
        "/health"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (!setup.IsInstalled && !AllowedPrefixes.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            logger.LogDebug("未安装拦截：{Path}", context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status423Locked;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(
                ApiResult.Fail("系统尚未安装，请先完成 /setup 安装向导", StatusCodes.Status423Locked, context.TraceIdentifier));
            return;
        }

        await next(context);
    }
}
