using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>用户列表 OData 分页查询处理器。</summary>
public sealed class QueryUsersHandler(IIdentityDbContext db)
    : IQueryHandler<ODataQuery<UserDto>, PagedResult<UserDto>>
{
    public Task<PagedResult<UserDto>> HandleAsync(ODataQuery<UserDto> query, CancellationToken ct = default) =>
        db.Users.AsNoTracking()
            .OrderByDescending(u => u.CreatedAtUtc)
            .ProjectToType<UserDto>(IdentityProjections.Config)
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>角色列表 OData 分页查询处理器。</summary>
public sealed class QueryRolesHandler(IIdentityDbContext db)
    : IQueryHandler<ODataQuery<RoleDto>, PagedResult<RoleDto>>
{
    public Task<PagedResult<RoleDto>> HandleAsync(ODataQuery<RoleDto> query, CancellationToken ct = default) =>
        db.Roles.AsNoTracking()
            .OrderByDescending(r => r.IsSystem).ThenBy(r => r.Name)
            .ProjectToType<RoleDto>(IdentityProjections.Config)
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>权限目录查询结果（分组列表 + 全部权限描述符）。</summary>
public sealed record PermissionCatalogResult(
    string[] Groups,
    IReadOnlyList<PermissionDescriptor> Items);

/// <summary>查询：系统全部已注册权限目录（按模块显示名分组）。</summary>
public sealed record ListPermissionsQuery : IQuery<PermissionCatalogResult>;

/// <summary>权限目录查询处理器。</summary>
public sealed class ListPermissionsHandler(IPermissionCatalog catalog)
    : IQueryHandler<ListPermissionsQuery, PermissionCatalogResult>
{
    public Task<PermissionCatalogResult> HandleAsync(ListPermissionsQuery query, CancellationToken ct = default)
    {
        var descriptors = catalog.Descriptors;
        var groups = descriptors.Select(d => d.Group).Distinct().ToArray();
        return Task.FromResult(new PermissionCatalogResult(groups, descriptors));
    }
}
