using BlazorBoilerplate.Core;

namespace Platform.Identity.Domain;

/// <summary>域事件：用户已创建（持久化成功后派发）。</summary>
public sealed record UserCreated(Guid UserId, string Email, DateTimeOffset OccurredOnUtc) : IDomainEvent
{
    public UserCreated(Guid userId, string email) : this(userId, email, DateTimeOffset.UtcNow) { }
}

/// <summary>
/// 用户聚合根：Email 为业务标识（唯一），密码只存哈希。
/// 持久化直接通过 IdentityDbContext.Users / UserRoles 映射到数据库。
/// </summary>
public sealed class User : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    private readonly List<Guid> _roleIds = [];

    private User() { }

    private User(Guid id, string email, string displayName, string passwordHash)
    {
        Id = id;
        Email = email;
        DisplayName = displayName;
        PasswordHash = passwordHash;
        IsActive = true;
        CreatedAtUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>登录邮箱（唯一）。</summary>
    public string Email { get; private set; } = "";

    /// <summary>显示名。</summary>
    public string DisplayName { get; private set; } = "";

    /// <summary>密码哈希（PBKDF2，Infrastructure.PasswordHasher 生成）。</summary>
    public string PasswordHash { get; private set; } = "";

    /// <summary>是否启用（禁用后不可登录，B4 登录体系接入时生效）。</summary>
    public bool IsActive { get; private set; }

    /// <summary>创建时间。</summary>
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

    /// <summary>所属角色 Id 集合。</summary>
    public IReadOnlyList<Guid> RoleIds => _roleIds;

    /// <summary>用户-角色关联导航集合（逻辑关联，由 NoForeignKeyMigrationsSqlGenerator 自动剥离物理外键）。</summary>
    public ICollection<UserRole> UserRoles { get; private set; } = [];

    /// <summary>新建用户（自动生成 Id）。</summary>
    public static User Create(string email, string displayName, string passwordHash)
        => Create(Guid.CreateVersion7(), email, displayName, passwordHash);

    /// <summary>用指定 Id 重建/新建用户（仓储重建聚合时传入持久化 Id）。</summary>
    public static User Create(Guid id, string email, string displayName, string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("邮箱不能为空", nameof(email));
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("显示名不能为空", nameof(displayName));
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new ArgumentException("密码哈希不能为空", nameof(passwordHash));

        var user = new User(id, email.Trim().ToLowerInvariant(), displayName.Trim(), passwordHash);
        user.Raise(new UserCreated(user.Id, user.Email));
        return user;
    }

    /// <summary>编辑基本信息。</summary>
    public void Update(string displayName, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("显示名不能为空", nameof(displayName));

        DisplayName = displayName.Trim();
        IsActive = isActive;
    }

    /// <summary>重置密码。</summary>
    public void ResetPassword(string newPasswordHash)
    {
        if (string.IsNullOrWhiteSpace(newPasswordHash))
            throw new ArgumentException("密码哈希不能为空", nameof(newPasswordHash));

        PasswordHash = newPasswordHash;
    }

    /// <summary>整体替换角色分配（不抛域事件：角色调整由审计侧按需记录）。</summary>
    public void ReplaceRoles(IEnumerable<Guid> roleIds)
    {
        _roleIds.Clear();
        _roleIds.AddRange(roleIds.Distinct());
    }
}
