using BlazorBoilerplate.Cqrs;

namespace Platform.Menus.Domain;

/// <summary>
/// 菜单聚合根（Smartstore MenuEntity 精简版，裁剪多语言 / Store / ACL）：
/// 一个"菜单集"（如顶部导航、页脚导航），旗下挂树形菜单项。
/// SystemName 是菜单的稳定标识（前端按 SystemName 取菜单渲染），创建后不可改；
/// IsSystemMenu 的菜单由代码消费，不可删除。
/// </summary>
public sealed class Menu : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    /// <summary>系统名（稳定标识，如 "main-nav"）。</summary>
    public string SystemName { get; private set; } = "";

    /// <summary>显示名（后台列表用）。</summary>
    public string Title { get; private set; } = "";

    /// <summary>渲染模板名（预留：Navbar / ListGroup / LinkList）。</summary>
    public string Template { get; private set; } = "";

    /// <summary>系统菜单（代码消费，后台不可删除、系统名只读）。</summary>
    public bool IsSystemMenu { get; private set; }

    /// <summary>是否启用（停用后前端不渲染该菜单）。</summary>
    public bool Published { get; private set; } = true;

    /// <summary>排序（多菜单渲染同一区域时）。</summary>
    public int DisplayOrder { get; private set; }

    /// <summary>创建时间（UTC）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间（审计侦听器写入）。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人（审计侦听器写入）。</summary>
    public string? DeletedBy { get; private set; }


    /// <summary>旗下菜单项导航集合（逻辑关联，物理外键由迁移生成器自动剥离）。</summary>
    public ICollection<MenuItem> Items { get; private set; } = [];

    private Menu() { }

    public static Menu Create(string systemName, string title, string template = "",
        bool published = true, int displayOrder = 0, bool isSystemMenu = false, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(systemName))
            throw new DomainRuleException("菜单系统名不能为空。");
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("菜单显示名不能为空。");

        return new Menu
        {
            Id = id ?? Guid.CreateVersion7(),
            SystemName = systemName.Trim(),
            Title = title.Trim(),
            Template = (template ?? "").Trim(),
            IsSystemMenu = isSystemMenu,
            Published = published,
            DisplayOrder = displayOrder,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>更新可编辑字段（系统名与系统标记创建后不可变）。</summary>
    public void Update(string title, string template, bool published, int displayOrder)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("菜单显示名不能为空。");

        Title = title.Trim();
        Template = (template ?? "").Trim();
        Published = published;
        DisplayOrder = displayOrder;
    }
}
