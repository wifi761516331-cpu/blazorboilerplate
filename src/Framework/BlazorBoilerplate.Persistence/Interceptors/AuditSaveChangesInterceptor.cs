using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 审计 SaveChanges 侦听器（参考 nopCommerce/ABP 审计范式）：
/// <list type="bullet">
/// <item><see cref="IAuditableEntity"/>：Added 自动填 CreatedAtUtc/CreatedBy，Modified 自动填 ModifiedAtUtc/ModifiedBy。</item>
/// <item><see cref="ISoftDeletableEntity"/>：Deleted 状态自动转为 IsDeleted=true 的标记更新（软删除），并记录删除人/时间。</item>
/// </list>
/// 经 <see cref="ModuleDbContextBase"/> 自动挂接，模块零代码接入；当前用户取自 IHttpContextAccessor（后台/无 HTTP 场景为 null）。
/// </summary>
public sealed class AuditSaveChangesInterceptor(
    IHttpContextAccessor? httpAccessor = null,
    ICurrentUser? currentUser = null,
    TimeProvider? timeProvider = null) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
            return;

        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var user = currentUser?.UserName ?? httpAccessor?.HttpContext?.User?.Identity?.Name;

        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is IAuditableEntity &&
                        e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        foreach (var entry in entries)
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Property(nameof(IAuditableEntity.CreatedAtUtc)).CurrentValue = now;
                    // 无 HTTP 上下文（后台任务/种子）时保留业务代码已赋的创建人，避免覆盖必填字段。
                    if (user is not null)
                        entry.Property(nameof(IAuditableEntity.CreatedBy)).CurrentValue = user;
                    break;

                case EntityState.Modified:
                    entry.Property(nameof(IAuditableEntity.CreatedAtUtc)).IsModified = false;
                    entry.Property(nameof(IAuditableEntity.CreatedBy)).IsModified = false;
                    entry.Property(nameof(IAuditableEntity.ModifiedAtUtc)).CurrentValue = now;
                    if (user is not null)
                        entry.Property(nameof(IAuditableEntity.ModifiedBy)).CurrentValue = user;
                    break;

                case EntityState.Deleted when entry.Entity is ISoftDeletableEntity:
                    // 软删除：物理 Delete 拦截为标记更新，查询过滤自动屏蔽
                    entry.State = EntityState.Modified;
                    entry.Property(nameof(IAuditableEntity.CreatedAtUtc)).IsModified = false;
                    entry.Property(nameof(IAuditableEntity.CreatedBy)).IsModified = false;
                    entry.Property(nameof(ISoftDeletableEntity.IsDeleted)).CurrentValue = true;
                    entry.Property(nameof(ISoftDeletableEntity.DeletedAtUtc)).CurrentValue = now;
                    entry.Property(nameof(ISoftDeletableEntity.DeletedBy)).CurrentValue = user;
                    entry.Property(nameof(IAuditableEntity.ModifiedAtUtc)).CurrentValue = now;
                    if (user is not null)
                        entry.Property(nameof(IAuditableEntity.ModifiedBy)).CurrentValue = user;
                    break;
            }
        }
    }
}
