namespace BlazorBoilerplate.Core;

/// <summary>
/// 审计实体契约：所有持久化实体统一实现。
/// <para>时间戳一律使用 <see cref="DateTimeOffset"/>（UTC），由 <c>AuditSaveChangesInterceptor</c> 写入
/// <see cref="DateTimeOffset.UtcNow"/>；实体以 <c>public get + private set</c> 实现（接口仅 get，C# 合法）。</para>
/// </summary>
public interface IAuditableEntity
{
    /// <summary>创建时间（UTC，侦听器写入）。</summary>
    DateTimeOffset CreatedAtUtc { get; }
    /// <summary>创建人（登录名，系统/后台为 null，侦听器写入）。</summary>
    string? CreatedBy { get; }
    /// <summary>最后修改时间（UTC，未修改为 null，侦听器写入）。</summary>
    DateTimeOffset? ModifiedAtUtc { get; }
    /// <summary>最后修改人（未修改为 null，侦听器写入）。</summary>
    string? ModifiedBy { get; }
}

/// <summary>
/// 软删除实体契约：Delete 操作被侦听器拦截转为 <c>IsDeleted = true</c> 标记更新，
/// 并由 ModuleDbContextBase 自动挂全局查询过滤（IsDeleted == false）——
/// 业务查询（含 OData/FindAsync）对软删数据天然不可见，无需逐处过滤。
/// </summary>
public interface ISoftDeletableEntity : IAuditableEntity
{
    /// <summary>软删除标记（侦听器写入）。</summary>
    bool IsDeleted { get; }
    /// <summary>删除时间（UTC，未删除为 null，侦听器写入）。</summary>
    DateTimeOffset? DeletedAtUtc { get; }
    /// <summary>删除人（未删除为 null，侦听器写入）。</summary>
    string? DeletedBy { get; }
}
