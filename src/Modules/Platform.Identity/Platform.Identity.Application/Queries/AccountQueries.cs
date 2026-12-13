using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Application;

/// <summary>当前用户所属组织机构行 DTO。</summary>
public sealed record UserOrganizationRow(
    Guid OrganizationId,
    string Code,
    string Name,
    string Description,
    string Position,
    bool IsPrimary,
    DateTime JoinedAtUtc);

/// <summary>当前登录用户完整个人资料 DTO。</summary>
public sealed record AccountProfileDto(
    Guid Id,
    string Email,
    string DisplayName,
    string AvatarUrl,
    string Signature,
    string Country,
    string Address,
    string Phone,
    string BackupEmail,
    string SecurityQuestion,
    bool HasSecurityQuestion,
    bool MfaEnabled,
    string MfaSecret,
    ExternalBindingItem[] Bindings,
    string[] Roles,
    IReadOnlyList<UserOrganizationRow> Organizations);

/// <summary>当前登录用户安全设置视图 DTO。</summary>
public sealed record AccountSecurityInfoDto(
    string Phone,
    string BackupEmail,
    string SecurityQuestion,
    bool HasSecurityQuestion,
    bool MfaEnabled,
    string MfaSecret);

/// <summary>国家/地区条目 DTO。</summary>
public sealed record RegionItem(string Code, string DisplayName, string EnglishName);

/// <summary>头像文件流读取结果。</summary>
public sealed record AvatarFileResult(Stream Stream, string ContentType);

/// <summary>查询：根据 JWT Claims 解析当前登录用户 ID。</summary>
public sealed record ResolveCurrentUserQuery(string? Email, string? UserIdRaw) : IQuery<Guid?>;

/// <summary>解析当前登录用户 ID 处理器。</summary>
public sealed class ResolveCurrentUserHandler(IIdentityDbContext db)
    : IQueryHandler<ResolveCurrentUserQuery, Guid?>
{
    public async Task<Guid?> HandleAsync(ResolveCurrentUserQuery query, CancellationToken ct = default)
    {
        var user = await AccountUserLookup.FindAsync(db, query.Email, query.UserIdRaw, ct);
        return user?.Id;
    }
}

/// <summary>查询：获取当前登录用户完整个人资料（含安全状态、外部绑定、角色与所属组织）。</summary>
public sealed record GetAccountProfileQuery(string? Email, string? UserIdRaw) : IQuery<AccountProfileDto?>;

/// <summary>获取当前用户个人资料处理器。</summary>
public sealed class GetAccountProfileHandler(IIdentityDbContext db)
    : IQueryHandler<GetAccountProfileQuery, AccountProfileDto?>
{
    public async Task<AccountProfileDto?> HandleAsync(GetAccountProfileQuery query, CancellationToken ct = default)
    {
        var user = await AccountUserLookup.FindAsync(db, query.Email, query.UserIdRaw, ct);
        if (user is null) return null;

        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id, ct)
            ?? UserProfile.Create(user.Id);

        var orgRows = await db.UserOrganizations.AsNoTracking()
            .Where(l => l.UserId == user.Id)
            .Join(db.OrganizationUnits.AsNoTracking(), l => l.OrganizationId, o => o.Id, (l, o) => new
            {
                o.Id,
                o.Code,
                o.Name,
                o.Description,
                l.Position,
                l.IsPrimary,
                l.JoinedAtUtc
            })
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var orgs = orgRows.Select(x => new UserOrganizationRow(
            x.Id, x.Code, x.Name, x.Description, x.Position, x.IsPrimary, x.JoinedAtUtc)).ToList();

        var bindings = AccountProfileHelper.ParseBindings(profile.ExternalBindingsJson);

        var roles = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == user.Id)
            .Join(db.Roles.AsNoTracking(), ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .ToArrayAsync(ct);

        return new AccountProfileDto(
            user.Id,
            user.Email,
            user.DisplayName,
            string.IsNullOrWhiteSpace(profile.AvatarUrl) ? "assets/avatar.svg" : profile.AvatarUrl,
            profile.Signature,
            string.IsNullOrWhiteSpace(profile.Country) ? "China" : profile.Country,
            profile.Address,
            profile.Phone,
            profile.BackupEmail,
            profile.SecurityQuestion,
            !string.IsNullOrWhiteSpace(profile.SecurityQuestion) && !string.IsNullOrWhiteSpace(profile.SecurityAnswerHash),
            profile.MfaEnabled,
            profile.MfaEnabled ? profile.MfaSecret : "",
            bindings.Values.ToArray(),
            roles,
            orgs);
    }
}

/// <summary>查询：获取当前用户安全设置。</summary>
public sealed record GetAccountSecurityQuery(Guid UserId) : IQuery<AccountSecurityInfoDto?>;

/// <summary>获取当前用户安全设置处理器。</summary>
public sealed class GetAccountSecurityHandler(IIdentityDbContext db)
    : IQueryHandler<GetAccountSecurityQuery, AccountSecurityInfoDto?>
{
    public async Task<AccountSecurityInfoDto?> HandleAsync(GetAccountSecurityQuery query, CancellationToken ct = default)
    {
        var exists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == query.UserId, ct);
        if (!exists) return null;

        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == query.UserId, ct)
            ?? UserProfile.Create(query.UserId);

        return new AccountSecurityInfoDto(
            profile.Phone,
            profile.BackupEmail,
            profile.SecurityQuestion,
            !string.IsNullOrWhiteSpace(profile.SecurityQuestion) && !string.IsNullOrWhiteSpace(profile.SecurityAnswerHash),
            profile.MfaEnabled,
            profile.MfaEnabled ? profile.MfaSecret : "");
    }
}

/// <summary>查询：系统内置全量国家/地区列表（中国置顶）。</summary>
public sealed record ListRegionsQuery : IQuery<RegionItem[]>;

/// <summary>国家/地区列表查询处理器。</summary>
public sealed class ListRegionsHandler : IQueryHandler<ListRegionsQuery, RegionItem[]>
{
    public Task<RegionItem[]> HandleAsync(ListRegionsQuery query, CancellationToken ct = default)
    {
        var map = new Dictionary<string, RegionItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                if (string.IsNullOrWhiteSpace(region.TwoLetterISORegionName) || region.TwoLetterISORegionName.Length != 2)
                    continue;
                map.TryAdd(region.TwoLetterISORegionName, new RegionItem(region.TwoLetterISORegionName, region.DisplayName, region.EnglishName));
            }
            catch
            {
                // 忽略非标准区域
            }
        }

        var list = map.Values
            .OrderByDescending(r => string.Equals(r.Code, "CN", StringComparison.OrdinalIgnoreCase))
            .ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        return Task.FromResult(list);
    }
}

/// <summary>查询：读取头像文件只读流与 Content-Type。</summary>
public sealed record GetAvatarFileQuery(string FileName) : IQuery<AvatarFileResult?>;

/// <summary>头像文件读取查询处理器。</summary>
public sealed class GetAvatarFileHandler(IAvatarStorage avatarStorage)
    : IQueryHandler<GetAvatarFileQuery, AvatarFileResult?>
{
    public Task<AvatarFileResult?> HandleAsync(GetAvatarFileQuery query, CancellationToken ct = default)
    {
        var opened = avatarStorage.OpenRead(query.FileName);
        return Task.FromResult(opened is null ? null : new AvatarFileResult(opened.Value.stream, opened.Value.contentType));
    }
}

internal static class AccountUserLookup
{
    public static async Task<User?> FindAsync(IIdentityDbContext db, string? email, string? userIdRaw, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(email))
        {
            var normalized = email.Trim().ToLowerInvariant();
            var byEmail = await query.FirstOrDefaultAsync(u => u.Email == normalized, ct);
            if (byEmail is not null) return byEmail;
        }

        if (Guid.TryParse(userIdRaw, out var id))
            return await query.FirstOrDefaultAsync(u => u.Id == id, ct);

        return null;
    }
}
