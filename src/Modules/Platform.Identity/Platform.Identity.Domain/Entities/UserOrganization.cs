using BlazorBoilerplate.Core;
namespace Platform.Identity.Domain;

/// <summary>用户-组织机构成员关系实体（含岗位/职务与主部门标记，由 EF Core 直接映射）。</summary>
public sealed class UserOrganization : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private UserOrganization() { }

    public Guid UserId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Position { get; private set; } = "";
    public bool IsPrimary { get; private set; }
    public DateTime JoinedAtUtc { get; private set; }

    public static UserOrganization Create(Guid userId, Guid organizationId, string? position, bool isPrimary) => new()
    {
        UserId = userId,
        OrganizationId = organizationId,
        Position = (position ?? "").Trim(),
        IsPrimary = isPrimary,
        JoinedAtUtc = DateTime.UtcNow
    };

    public void UpdateAssignment(string? position, bool isPrimary)
    {
        Position = (position ?? "").Trim();
        IsPrimary = isPrimary;
    }

    public void ClearPrimary() => IsPrimary = false;
}

