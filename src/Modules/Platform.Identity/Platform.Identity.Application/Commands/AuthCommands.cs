using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace Platform.Identity.Application;

/// <summary>认证令牌签发载荷。</summary>
public sealed record AuthTokenPayload(
    string Token,
    string RefreshToken,
    long ExpiresAt,
    string Email,
    string DisplayName,
    string[] Roles,
    string[] Permissions);

/// <summary>认证命令执行结果（区分 400 参数错误与 401 认证失败）。</summary>
public sealed record AuthOutcome(
    bool Succeeded,
    string? Error,
    bool IsBadRequest,
    AuthTokenPayload? Payload)
{
    public static AuthOutcome Ok(AuthTokenPayload payload) => new(true, null, false, payload);
    public static AuthOutcome BadRequest(string error) => new(false, error, true, null);
    public static AuthOutcome Unauthorized(string error) => new(false, error, false, null);
}

/// <summary>命令：邮箱 + 密码登录并签发双令牌。</summary>
public sealed record LoginCommand(string Email, string Password) : ICommand<AuthOutcome>;

/// <summary>登录命令处理器。</summary>
public sealed class LoginCommandHandler(
    IIdentityDbContext db,
    JwtTokenService tokens,
    IPermissionCatalog permissionCatalog)
    : ICommandHandler<LoginCommand, AuthOutcome>
{
    public async Task<AuthOutcome> HandleAsync(LoginCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Email) || string.IsNullOrWhiteSpace(command.Password))
            return AuthOutcome.BadRequest("邮箱和密码不能为空");

        var normalized = command.Email.Trim().ToLowerInvariant();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == normalized, ct);
        if (user is null || !user.IsActive || !PasswordHasher.Verify(command.Password, user.PasswordHash))
            return AuthOutcome.Unauthorized("邮箱或密码错误");

        var payload = await AuthTokenIssuer.IssueAsync(db, tokens, permissionCatalog, user, ct);
        return AuthOutcome.Ok(payload);
    }
}

/// <summary>命令：校验 RefreshToken 并滚动签发新双令牌。</summary>
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthOutcome>;

/// <summary>刷新令牌命令处理器。</summary>
public sealed class RefreshTokenCommandHandler(
    IIdentityDbContext db,
    JwtTokenService tokens,
    IPermissionCatalog permissionCatalog)
    : ICommandHandler<RefreshTokenCommand, AuthOutcome>
{
    public async Task<AuthOutcome> HandleAsync(RefreshTokenCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
            return AuthOutcome.Unauthorized("缺少刷新令牌");

        using var payload = tokens.Validate(command.RefreshToken, JwtTokenService.RefreshType);
        if (payload is null)
            return AuthOutcome.Unauthorized("刷新令牌无效或已过期，请重新登录");

        var email = JwtTokenService.ReadString(payload.RootElement, "email");
        if (string.IsNullOrWhiteSpace(email))
            return AuthOutcome.Unauthorized("刷新令牌载荷无效");

        var normalized = email.Trim().ToLowerInvariant();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == normalized, ct);
        if (user is null || !user.IsActive)
            return AuthOutcome.Unauthorized("账号不存在或已被禁用");

        var issued = await AuthTokenIssuer.IssueAsync(db, tokens, permissionCatalog, user, ct);
        return AuthOutcome.Ok(issued);
    }
}

/// <summary>双令牌签发辅助（汇总角色权限 + 部门权限 + Administrators 全集）。</summary>
internal static class AuthTokenIssuer
{
    public static async Task<AuthTokenPayload> IssueAsync(
        IIdentityDbContext db,
        JwtTokenService tokens,
        IPermissionCatalog permissionCatalog,
        User user,
        CancellationToken ct)
    {
        var roleRows = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == user.Id)
            .Join(db.Roles.AsNoTracking(), ur => ur.RoleId, r => r.Id, (ur, r) => new { r.Id, r.Name })
            .ToListAsync(ct);

        var roleIds = roleRows.Select(r => r.Id).ToList();
        var roles = roleRows.Select(r => r.Name).ToList();
        var permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (roleIds.Count > 0)
        {
            var rolePerms = await db.RolePermissions.AsNoTracking()
                .Where(rp => roleIds.Contains(rp.RoleId))
                .Select(rp => rp.Permission)
                .ToListAsync(ct);
            foreach (var p in rolePerms) permissions.Add(p);
        }

        // 合并用户所属部门被授予的部门权限
        var orgPermissions = await db.UserOrganizations.AsNoTracking()
            .Where(u => u.UserId == user.Id)
            .Join(db.OrganizationPermissions.AsNoTracking(),
                u => u.OrganizationId,
                p => p.OrganizationId,
                (_, p) => p.Permission)
            .Distinct()
            .ToArrayAsync(ct);
        foreach (var p in orgPermissions) permissions.Add(p);

        if (roles.Contains("Administrators", StringComparer.OrdinalIgnoreCase))
        {
            foreach (var p in permissionCatalog.AllKeys) permissions.Add(p);
        }

        var accessToken = tokens.IssueAccessToken(user.Id, user.Email, user.DisplayName, roles, permissions.ToArray());
        var refreshToken = tokens.IssueRefreshToken(user.Id, user.Email);
        var expiresAt = JwtTokenService.ReadExpirationUnix(accessToken)
            ?? DateTimeOffset.UtcNow.AddSeconds(tokens.AccessLifetimeSeconds).ToUnixTimeSeconds();

        return new AuthTokenPayload(
            accessToken,
            refreshToken,
            expiresAt,
            user.Email,
            user.DisplayName,
            roles.ToArray(),
            permissions.ToArray());
    }
}
