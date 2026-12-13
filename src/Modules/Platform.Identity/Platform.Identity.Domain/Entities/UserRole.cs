using BlazorBoilerplate.Cqrs;
namespace Platform.Identity.Domain;

/// <summary>用户-角色关联实体（无外键策略，由 EF Core 直接映射）。</summary>
public sealed class UserRole : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private UserRole() { }

    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }
    public Role Role { get; private set; } = null!;

    public static UserRole Create(Guid userId, Guid roleId) => new() { UserId = userId, RoleId = roleId };
}

/// <summary>角色-权限关联实体（无外键策略，由 EF Core 直接映射）。</summary>
public sealed class RolePermission : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private RolePermission() { }

    public Guid RoleId { get; private set; }
    public string Permission { get; private set; } = "";

    public static RolePermission Create(Guid roleId, string permission) => new() { RoleId = roleId, Permission = permission };
}

/// <summary>组织/部门-权限关联实体（无外键策略，由 EF Core 直接映射；成员自动继承所属部门的权限集合）。</summary>
public sealed class OrganizationPermission : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private OrganizationPermission() { }

    public Guid OrganizationId { get; private set; }
    public string Permission { get; private set; } = "";

    public static OrganizationPermission Create(Guid organizationId, string permission) =>
        new() { OrganizationId = organizationId, Permission = permission };
}

