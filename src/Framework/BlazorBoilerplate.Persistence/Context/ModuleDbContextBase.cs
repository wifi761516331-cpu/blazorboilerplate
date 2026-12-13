using System.Linq.Expressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 模块 DbContext 基类：
/// <list type="bullet">
/// <item>构造时登记到 <see cref="DbContextTransactionRegistry"/>，使当前 Scope 内所有 DbContext 自动纳入命令事务。</item>
/// <item>提交成功后自动收集并派发被跟踪聚合根（<see cref="IHasDomainEvents"/>）的领域事件。</item>
/// <item>自动挂接 <see cref="AuditSaveChangesInterceptor"/>（审计字段填充 + 软删除拦截）。</item>
/// <item>OnModelCreating 自动为 <see cref="ISoftDeletableEntity"/> 实体挂全局查询过滤（IsDeleted == false）——
/// 派生类需调用 <c>base.OnModelCreating(modelBuilder)</c>。</item>
/// </list>
/// 后台/设计时无 <see cref="IDispatcher"/> 时安全跳过。
/// </summary>
public abstract class ModuleDbContextBase : DbContext
{
    private readonly IDispatcher? _dispatcher;
    private readonly IHttpContextAccessor? _httpAccessor;
    private readonly ICurrentUser? _currentUser;
    private readonly TimeProvider? _timeProvider;
    private AuditSaveChangesInterceptor? _auditInterceptor;

    protected ModuleDbContextBase(
        DbContextOptions options,
        IDispatcher? dispatcher = null,
        IHttpContextAccessor? httpAccessor = null,
        DbContextTransactionRegistry? registry = null,
        ICurrentUser? currentUser = null,
        TimeProvider? timeProvider = null) : base(options)
    {
        _dispatcher = dispatcher;
        _httpAccessor = httpAccessor;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        registry?.Register(this);
    }

    /// <summary>当前请求用户名（优先来自 ICurrentUser，回退到 IHttpContextAccessor，后台任务为 null）。</summary>
    protected string? CurrentUserName => _currentUser?.UserName ?? _httpAccessor?.HttpContext?.User?.Identity?.Name;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // 幂等挂接审计侦听器（避免重复 Add）
        var core = optionsBuilder.Options.Extensions.OfType<CoreOptionsExtension>().FirstOrDefault();
        var alreadyAdded = core?.Interceptors?.Any(i => i is AuditSaveChangesInterceptor) == true;
        if (!alreadyAdded)
            optionsBuilder.AddInterceptors(_auditInterceptor ??= new AuditSaveChangesInterceptor(_httpAccessor, _currentUser, _timeProvider));

        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 软删除实体自动挂全局查询过滤（跳过 TPH 派生类型，EF Core 仅允许在根实体类型挂 HasQueryFilter）
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.BaseType is not null)
                continue;
            if (!typeof(ISoftDeletableEntity).IsAssignableFrom(entityType.ClrType))
                continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var filter = Expression.Lambda(
                Expression.Equal(
                    Expression.Property(parameter, nameof(ISoftDeletableEntity.IsDeleted)),
                    Expression.Constant(false)),
                parameter);
            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
        }

        SqliteDateTimeOffsetSupport.Apply(modelBuilder, Database.IsSqlite());

        base.OnModelCreating(modelBuilder);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var aggregates = ChangeTracker.Entries<IHasDomainEvents>()
            .Select(e => e.Entity)
            .Where(e => e.DomainEvents.Count > 0)
            .ToList();

        var result = await base.SaveChangesAsync(cancellationToken);

        // 领域事件在事务内同步派发（事务边界由外层 TransactionBehavior 统一管理）。
        if (_dispatcher is not null && aggregates.Count > 0)
        {
            foreach (var aggregate in aggregates)
                await aggregate.DispatchAndClearAsync(_dispatcher, cancellationToken);
        }

        return result;
    }
}
