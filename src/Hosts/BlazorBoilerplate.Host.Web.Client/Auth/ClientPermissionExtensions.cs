using System.Security.Claims;

namespace BlazorBoilerplate.Host.Web.Client.Auth;

/// <summary>
/// 客户端/双端通用权限码判断扩展（与后端 [RequirePermission] 及 BlazorBoilerplate.Abstractions 语义一致）。
/// </summary>
public static class ClientPermissionExtensions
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

