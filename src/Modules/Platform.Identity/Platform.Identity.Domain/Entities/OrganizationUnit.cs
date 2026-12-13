using BlazorBoilerplate.Core;

namespace Platform.Identity.Domain;

/// <summary>组织机构聚合根（支持树形层级，由 EF Core 直接映射）。</summary>
public sealed class OrganizationUnit : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    private OrganizationUnit() { }

    public Guid? ParentId { get; private set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public int SortOrder { get; private set; }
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

    public static OrganizationUnit Create(Guid? parentId, string code, string name, string? description, int sortOrder = 0)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("组织编码和名称不能为空。");

        return new OrganizationUnit
        {
            Id = Guid.CreateVersion7(),
            ParentId = parentId,
            Code = code.Trim().ToUpperInvariant(),
            Name = name.Trim(),
            Description = (description ?? "").Trim(),
            SortOrder = sortOrder,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    public void Update(Guid? parentId, string name, string? description, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("组织名称不能为空。");
        if (parentId == Id)
            throw new DomainRuleException("不能将组织设为自身的下级。");

        ParentId = parentId;
        Name = name.Trim();
        Description = (description ?? "").Trim();
        SortOrder = sortOrder;
    }
}

