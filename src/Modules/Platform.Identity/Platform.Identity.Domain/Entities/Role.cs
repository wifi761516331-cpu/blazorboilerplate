using BlazorBoilerplate.Core;

namespace Platform.Identity.Domain;

/// <summary>域事件：角色信息或权限集已变更（持久化成功后派发）。</summary>
public sealed record RolePermissionsChanged(Guid RoleId, string RoleName, DateTimeOffset OccurredOnUtc) : IDomainEvent
{
    public RolePermissionsChanged(Guid roleId, string roleName) : this(roleId, roleName, DateTimeOffset.UtcNow) { }
}

/// <summary>
/// 角色聚合根：Name 唯一；权限集以字符串列表存储。
/// 系统角色（IsSystem）不可删除、不可改名（权限可调）。
/// </summary>
public sealed class Role : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    private readonly List<string> _permissions = [];

    private Role() { }

    private Role(Guid id, string name, string description, bool isSystem)
    {
        Id = id;
        Name = name;
        Description = description;
        IsSystem = isSystem;
        CreatedAtUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>角色名（唯一，如 Administrators）。</summary>
    public string Name { get; private set; } = "";

    /// <summary>描述。</summary>
    public string Description { get; private set; } = "";

    /// <summary>系统角色：不可删除/改名。</summary>
    public bool IsSystem { get; private set; }

    /// <summary>创建时间（审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人。</summary>
    public string? DeletedBy { get; private set; }

    /// <summary>权限点集合。</summary>
    public IReadOnlyList<string> Permissions => _permissions;

    /// <summary>角色-权限关联导航集合（逻辑关联，物理外键由迁移生成器自动剥离）。</summary>
    public ICollection<RolePermission> RolePermissions { get; private set; } = [];

    /// <summary>用户-角色关联导航集合（逻辑关联，物理外键由迁移生成器自动剥离）。</summary>
    public ICollection<UserRole> UserRoles { get; private set; } = [];

    /// <summary>新建角色（自动生成 Id）。</summary>
    public static Role Create(string name, string description, IEnumerable<string> permissions, bool isSystem = false)
        => Create(Guid.CreateVersion7(), name, description, permissions, isSystem);

    /// <summary>用指定 Id 重建/新建角色（仓储重建聚合时传入持久化 Id）。</summary>
    public static Role Create(Guid id, string name, string description, IEnumerable<string> permissions, bool isSystem = false)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("角色名不能为空", nameof(name));

        var role = new Role(id, name.Trim(), description?.Trim() ?? "", isSystem);
        role._permissions.AddRange(permissions.Distinct());
        role.Raise(new RolePermissionsChanged(role.Id, role.Name));
        return role;
    }

    /// <summary>更新角色信息（系统角色不允许改名）。</summary>
    public void UpdateInfo(string name, string description)
    {
        if (IsSystem && !string.Equals(name.Trim(), Name, StringComparison.Ordinal))
            throw new InvalidOperationException("系统角色不允许改名");

        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("角色名不能为空", nameof(name));

        Name = name.Trim();
        Description = description?.Trim() ?? "";
    }

    /// <summary>整体替换权限集（validKeys 为权限目录全集，由应用层传入——聚合目录 ∪ 静态兜底）。</summary>
    public void ReplacePermissions(IEnumerable<string> permissions, IReadOnlyCollection<string> validKeys)
    {
        var list = permissions.Distinct().ToList();
        var invalid = list.Where(p => !validKeys.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (invalid.Count > 0)
            throw new InvalidOperationException($"未知权限点：{string.Join(", ", invalid)}");

        _permissions.Clear();
        _permissions.AddRange(list);
        Raise(new RolePermissionsChanged(Id, Name));
    }

    /// <summary>仓储加载关联权限时水合内存集合（不触发域事件）。</summary>
    internal void HydratePermissions(IEnumerable<string> permissions)
    {
        _permissions.Clear();
        _permissions.AddRange(permissions);
    }
}
