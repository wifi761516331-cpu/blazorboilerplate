using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Application;

/// <summary>组织列表项 DTO（含成员数与权限数统计）。</summary>
public sealed record OrganizationListItem(
    Guid Id,
    Guid? ParentId,
    string Code,
    string Name,
    string Description,
    int SortOrder,
    DateTimeOffset CreatedAtUtc,
    int MemberCount,
    int PermissionCount);

/// <summary>组织成员行 DTO。</summary>
public sealed record OrganizationMemberRow(
    Guid UserId,
    string Email,
    string DisplayName,
    bool IsActive,
    Guid OrganizationId,
    string OrganizationName,
    string Position,
    bool IsPrimary,
    DateTime JoinedAtUtc);

/// <summary>组织成员选择下拉用户 DTO。</summary>
public sealed record OrganizationUserLookupItem(
    Guid Id,
    string Email,
    string DisplayName,
    bool IsActive);

/// <summary>查询：组织列表（含成员数和权限数）。</summary>
public sealed record ListOrganizationsQuery : IQuery<IReadOnlyList<OrganizationListItem>>;

/// <summary>组织列表查询处理器。</summary>
public sealed class ListOrganizationsHandler(IIdentityDbContext db)
    : IQueryHandler<ListOrganizationsQuery, IReadOnlyList<OrganizationListItem>>
{
    public async Task<IReadOnlyList<OrganizationListItem>> HandleAsync(ListOrganizationsQuery query, CancellationToken ct = default)
    {
        var orgs = await db.OrganizationUnits.AsNoTracking()
            .OrderBy(o => o.SortOrder)
            .ThenBy(o => o.Name)
            .ToListAsync(ct);

        var counts = await db.UserOrganizations.AsNoTracking()
            .GroupBy(x => x.OrganizationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var permCounts = await db.OrganizationPermissions.AsNoTracking()
            .GroupBy(x => x.OrganizationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return orgs.Select(o => new OrganizationListItem(
            o.Id,
            o.ParentId,
            o.Code,
            o.Name,
            o.Description,
            o.SortOrder,
            o.CreatedAtUtc,
            counts.TryGetValue(o.Id, out var c) ? c : 0,
            permCounts.TryGetValue(o.Id, out var pc) ? pc : 0)).ToList();
    }
}

/// <summary>查询：指定组织的成员列表。</summary>
public sealed record ListOrganizationMembersQuery(Guid OrganizationId) : IQuery<IReadOnlyList<OrganizationMemberRow>>;

/// <summary>组织成员列表查询处理器。</summary>
public sealed class ListOrganizationMembersHandler(IIdentityDbContext db)
    : IQueryHandler<ListOrganizationMembersQuery, IReadOnlyList<OrganizationMemberRow>>
{
    public async Task<IReadOnlyList<OrganizationMemberRow>> HandleAsync(ListOrganizationMembersQuery query, CancellationToken ct = default)
    {
        var org = await db.OrganizationUnits.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.OrganizationId, ct);
        if (org is null) return [];

        var rows = await db.UserOrganizations.AsNoTracking()
            .Where(l => l.OrganizationId == query.OrganizationId)
            .Join(db.Users.AsNoTracking(), l => l.UserId, u => u.Id, (l, u) => new
            {
                u.Id,
                u.Email,
                u.DisplayName,
                u.IsActive,
                l.OrganizationId,
                l.Position,
                l.IsPrimary,
                l.JoinedAtUtc
            })
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.DisplayName)
            .ToListAsync(ct);

        return rows.Select(x => new OrganizationMemberRow(
            x.Id, x.Email, x.DisplayName, x.IsActive, x.OrganizationId, org.Name, x.Position, x.IsPrimary, x.JoinedAtUtc)).ToList();
    }
}

/// <summary>查询：指定组织已被授予的权限集合。</summary>
public sealed record GetOrganizationPermissionsQuery(Guid OrganizationId) : IQuery<string[]>;

/// <summary>组织权限查询处理器。</summary>
public sealed class GetOrganizationPermissionsHandler(IIdentityDbContext db)
    : IQueryHandler<GetOrganizationPermissionsQuery, string[]>
{
    public Task<string[]> HandleAsync(GetOrganizationPermissionsQuery query, CancellationToken ct = default) =>
        db.OrganizationPermissions.AsNoTracking()
            .Where(x => x.OrganizationId == query.OrganizationId)
            .OrderBy(x => x.Permission)
            .Select(x => x.Permission)
            .ToArrayAsync(ct);
}

/// <summary>查询：组织成员选择下拉用户列表。</summary>
public sealed record LookupOrganizationUsersQuery : IQuery<IReadOnlyList<OrganizationUserLookupItem>>;

/// <summary>组织成员选择下拉用户查询处理器。</summary>
public sealed class LookupOrganizationUsersHandler(IIdentityDbContext db)
    : IQueryHandler<LookupOrganizationUsersQuery, IReadOnlyList<OrganizationUserLookupItem>>
{
    public async Task<IReadOnlyList<OrganizationUserLookupItem>> HandleAsync(LookupOrganizationUsersQuery query, CancellationToken ct = default) =>
        await db.Users.AsNoTracking()
            .OrderBy(u => u.DisplayName)
            .Select(u => new OrganizationUserLookupItem(u.Id, u.Email, u.DisplayName, u.IsActive))
            .ToListAsync(ct);
}
