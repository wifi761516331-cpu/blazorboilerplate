using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 基于 <see cref="IHttpContextAccessor"/> 的默认 <see cref="ICurrentUser"/> 实现（无 HTTP 上下文时安全降级为匿名）。
/// </summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor? httpAccessor = null) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpAccessor?.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public string? UserId =>
        Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? Principal?.FindFirstValue("sub");

    public string? UserName =>
        Principal?.Identity?.Name
        ?? Principal?.FindFirstValue(ClaimTypes.Name)
        ?? Email;

    public string? Email =>
        Principal?.FindFirstValue(ClaimTypes.Email)
        ?? Principal?.FindFirstValue("email");

    public IReadOnlyCollection<string> Roles =>
        Principal?.Claims
            .Where(c => c.Type is ClaimTypes.Role or "role")
            .Select(c => c.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
        ?? [];

    public IReadOnlyCollection<string> Permissions =>
        Principal?.Claims
            .Where(c => string.Equals(c.Type, "perm", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
        ?? [];

    public bool HasPermission(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission) || Principal is null)
            return false;

        return Principal.Claims.Any(c =>
            string.Equals(c.Type, "perm", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(c.Value, "*", StringComparison.Ordinal)
                || string.Equals(c.Value, permission, StringComparison.OrdinalIgnoreCase)));
    }
}

