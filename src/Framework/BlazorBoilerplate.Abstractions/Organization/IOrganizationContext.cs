namespace BlazorBoilerplate.Abstractions.Organization;

/// <summary>
/// 当前请求的数据权限组织上下文：解析用户所属组织及向下可见范围。
/// <para>由身份模块实现并注册为 Scoped 服务；框架层（Persistence）只依赖本契约，不反向查询模块表。</para>
/// <para>非 HTTP 场景（后台任务 / 种子 / 单元测试）应安全降级：
/// <see cref="IsBypassed"/> 为 true 或 <see cref="VisibleOrganizationIds"/> 为空，均不会误伤数据。</para>
/// </summary>
public interface IOrganizationContext
{
    /// <summary>当前生效的组织 Id（用户主组织）；无组织时为 null。</summary>
    Guid? CurrentOrganizationId { get; }

    /// <summary>
    /// 当前用户可见的组织 Id 集合 = 当前组织 + 沿 ParentId 向下递归收集的所有后代。
    /// <para>采用"上级看下级"语义：根节点可见整棵树，叶子节点只可见自己。</para>
    /// <para><see cref="IsBypassed"/> 为 true 时本集合不参与过滤。</para>
    /// </summary>
    IReadOnlyCollection<Guid> VisibleOrganizationIds { get; }

    /// <summary>是否绕过组织过滤（管理员 / 后台任务）；true 时可见全部数据。</summary>
    bool IsBypassed { get; }
}
