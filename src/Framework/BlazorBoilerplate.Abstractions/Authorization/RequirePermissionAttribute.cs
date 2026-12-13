using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台统一权限守卫特性：校验当前用户 Claims 是否包含指定权限码（或通配符 "*"）。
/// 未登录返回 401，缺少权限返回 403；与宿主 AppBearerHandler 写入的 "perm" Claim 对齐。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(params string[] permissions) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new ObjectResult(ApiResult.Fail("未登录或登录已过期。", StatusCodes.Status401Unauthorized, context.HttpContext.TraceIdentifier))
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        foreach (var permission in permissions)
        {
            var ok = user.FindAll("perm").Any(c =>
                c.Value == "*" || string.Equals(c.Value, permission, StringComparison.OrdinalIgnoreCase));
            if (!ok)
            {
                context.Result = new ObjectResult(ApiResult.Fail($"无权执行该操作（缺少权限：{permission}）。", StatusCodes.Status403Forbidden, context.HttpContext.TraceIdentifier))
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
                return;
            }
        }

        await next();
    }
}

