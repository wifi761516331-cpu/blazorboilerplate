namespace BlazorBoilerplate.Abstractions.Organization;

/// <summary>
/// 组织归属实体契约：标记该实体的数据归属于某个组织，需按组织可见范围过滤。
/// <para>只有实现了本接口的实体才会被 <c>ModuleDbContextBase</c> 挂全局查询过滤、
/// 被 <c>AuditSaveChangesInterceptor</c> 在新增时自动注入 OrganizationId；未实现的实体零改动。</para>
/// <para>与 <c>IAuditableEntity</c> / <c>ISoftDeletableEntity</c> 一样采用 public get + private set 实现。</para>
/// </summary>
public interface IOrganizationOwned
{
    /// <summary>数据归属组织 Id；由审计侦听器在 Added 时从当前组织注入，业务代码无需赋值。</summary>
    Guid OrganizationId { get; }
}
