using System.Security.Claims;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 统一权限码判断扩展（供 Web 宿主与全部模块前端 RCL 共用，与后端 [RequirePermission] 语义一致）：
/// 读取当前用户的 "perm" claims，支持 "*" 超级权限、精确匹配以及 ".write" 覆盖 ".create/.update/.delete"。
/// </summary>
public static class PermissionClaimsExtensions
{
    public static bool HasPermission(this ClaimsPrincipal? user, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return true;
        if (user?.Identity?.IsAuthenticated != true)
            return false;

        if (user.FindAll("perm").Any(c =>
                c.Value == "*" || string.Equals(c.Value, code, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (code.EndsWith(".create", StringComparison.OrdinalIgnoreCase) ||
            code.EndsWith(".update", StringComparison.OrdinalIgnoreCase) ||
            code.EndsWith(".delete", StringComparison.OrdinalIgnoreCase))
        {
            var lastDot = code.LastIndexOf('.');
            if (lastDot > 0)
            {
                var writeCode = string.Concat(code.AsSpan(0, lastDot), ".write");
                return user.FindAll("perm").Any(c =>
                    string.Equals(c.Value, writeCode, StringComparison.OrdinalIgnoreCase));
            }
        }

        return false;
    }
}

