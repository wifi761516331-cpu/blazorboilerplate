using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Organization;
using BlazorBoilerplate.Core;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 模块 DbContext 基类：
/// <list type="bullet">
/// <item>构造时登记到 <see cref="DbContextTransactionRegistry"/>，使当前 Scope 内所有 DbContext 自动纳入命令事务。</item>
/// <item>提交成功后自动收集并派发被跟踪聚合根（<see cref="IHasDomainEvents"/>）的领域事件。</item>
/// <item>自动挂接 <see cref="AuditSaveChangesInterceptor"/>（审计字段填充 + 软删除拦截 + 组织归属注入）。</item>
/// <item>OnModelCreating 自动挂全局查询过滤：单一 lambda 内用 AndAlso 组合软删除（IsDeleted == false）
/// 与组织可见范围（OrganizationId ∈ VisibleIds）；派生类需调用 <c>base.OnModelCreating(modelBuilder)</c>。</item>
/// </list>
/// 后台/设计时无 <see cref="IDispatcher"/> 时安全跳过。
/// </summary>
public abstract class ModuleDbContextBase : DbContext
{
    private static readonly MethodInfo EnumerableContains =
        typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2);

    private readonly IDispatcher? _dispatcher;
    private readonly IHttpContextAccessor? _httpAccessor;
    private readonly ICurrentUser? _currentUser;
    private readonly IOrganizationContext? _explicitOrgContext;
    private readonly TimeProvider? _timeProvider;
    private AuditSaveChangesInterceptor? _auditInterceptor;

    protected ModuleDbContextBase(
        DbContextOptions options,
        IDispatcher? dispatcher = null,
        IHttpContextAccessor? httpAccessor = null,
        DbContextTransactionRegistry? registry = null,
        ICurrentUser? currentUser = null,
        TimeProvider? timeProvider = null,
        IOrganizationContext? organizationContext = null) : base(options)
    {
        _dispatcher = dispatcher;
        _httpAccessor = httpAccessor;
        _currentUser = currentUser;
        _explicitOrgContext = organizationContext;
        _timeProvider = timeProvider;
        registry?.Register(this);
    }

    /// <summary>当前请求用户名（优先来自 ICurrentUser，回退到 IHttpContextAccessor，后台任务为 null）。须 public：组织过滤表达式会引用。</summary>
    public string? CurrentUserName => _currentUser?.UserName ?? _httpAccessor?.HttpContext?.User?.Identity?.Name;

    /// <summary>
    /// 组织上下文：优先显式注入，其次从当前请求服务容器解析（各模块 DbContext 无需改构造函数即可接入）。
    /// 后台任务 / 设计时无请求上下文时为 null → 组织过滤放行（不过滤），符合"后台看全量"语义。
    /// </summary>
    private IOrganizationContext? OrgContext =>
        _explicitOrgContext ?? _httpAccessor?.HttpContext?.RequestServices.GetService<IOrganizationContext>();

    /// <summary>查询过滤用：是否跳过组织过滤（无上下文 / 管理员 bypass）。须 public：查询过滤表达式由 EF Core 跨程序集编译。</summary>
    public bool OrganizationFilterBypassed => OrgContext is null || OrgContext.IsBypassed;

    /// <summary>查询过滤用：当前可见组织 Id 集合。</summary>
    public IReadOnlyCollection<Guid> VisibleOrganizationIds => OrgContext?.VisibleOrganizationIds ?? [];

    /// <summary>查询过滤用：当前用户是否有明确组织（无组织时降级为"只看自己创建的"）。</summary>
    public bool HasOrganization => OrgContext?.CurrentOrganizationId.HasValue == true;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // 幂等挂接审计侦听器（避免重复 Add）
        var core = optionsBuilder.Options.Extensions.OfType<CoreOptionsExtension>().FirstOrDefault();
        var alreadyAdded = core?.Interceptors?.Any(i => i is AuditSaveChangesInterceptor) == true;
        if (!alreadyAdded)
            optionsBuilder.AddInterceptors(_auditInterceptor ??= new AuditSaveChangesInterceptor(
                _httpAccessor, _currentUser, _timeProvider, OrgContext));

        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 单一 HasQueryFilter 内组合多个条件（EF Core 每实体仅允许一个过滤，后挂覆盖先挂）。
        // Expression.Constant(this) + 实例成员访问：EF Core 在每次查询时用当前 DbContext 实例求值成员
        // （多租户 filter 标准模式），因此请求级组织上下文能被正确读取，而非固化为建模时的瞬时值。
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.BaseType is not null)
                continue; // 跳过 TPH 派生类型，EF Core 仅允许在根实体挂过滤

            var clrType = entityType.ClrType;
            var softDelete = typeof(ISoftDeletableEntity).IsAssignableFrom(clrType);
            var orgOwned = typeof(IOrganizationOwned).IsAssignableFrom(clrType);
            if (!softDelete && !orgOwned)
                continue;

            var parameter = Expression.Parameter(clrType, "e");
            Expression? body = null;

            if (softDelete)
                body = Expression.Equal(
                    Expression.Property(parameter, nameof(ISoftDeletableEntity.IsDeleted)),
                    Expression.Constant(false));

            if (orgOwned)
            {
                var orgFilter = BuildOrganizationFilter(parameter, clrType);
                body = body is null ? orgFilter : Expression.AndAlso(body, orgFilter);
            }

            if (body is not null)
                modelBuilder.Entity(clrType).HasQueryFilter(Expression.Lambda(body, parameter));
        }

        SqliteDateTimeOffsetSupport.Apply(modelBuilder, Database.IsSqlite());

        // 统一适配软删除唯一索引过滤语法：PostgreSQL 用 "\"IsDeleted\" = false"，MySQL 不支持 filtered index 则清除
        if (Database.IsNpgsql() || Database.ProviderName?.Contains("MySql", StringComparison.OrdinalIgnoreCase) == true)
        {
            var isPg = Database.IsNpgsql();
            foreach (var index in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetIndexes()))
            {
                if (string.Equals(index.GetFilter(), "[IsDeleted] = 0", StringComparison.OrdinalIgnoreCase))
                    index.SetFilter(isPg ? "\"IsDeleted\" = false" : null);
            }
        }

        base.OnModelCreating(modelBuilder);
    }

    /// <summary>
    /// 组织过滤表达式：bypass 时恒真；否则"组织 Id ∈ 可见集合"，
    /// 无组织用户降级为"只看自己创建的"（实体实现 IAuditableEntity 且当前用户非空时）。
    /// </summary>
    private Expression BuildOrganizationFilter(ParameterExpression parameter, Type clrType)
    {
        var self = Expression.Constant(this);
        var bypassed = Expression.Property(self, nameof(OrganizationFilterBypassed));

        var visible = Expression.Property(self, nameof(VisibleOrganizationIds));
        var orgId = Expression.Property(parameter, nameof(IOrganizationOwned.OrganizationId));
        var inScope = Expression.Call(
            EnumerableContains.MakeGenericMethod(typeof(Guid)), visible, orgId);

        Expression fallback = Expression.Constant(false);
        if (typeof(IAuditableEntity).IsAssignableFrom(clrType))
        {
            var hasOrg = Expression.Property(self, nameof(HasOrganization));
            var createdBy = Expression.Property(parameter, nameof(IAuditableEntity.CreatedBy));
            var currentUser = Expression.Property(self, nameof(CurrentUserName));
            var userPresent = Expression.NotEqual(currentUser, Expression.Constant(null, typeof(string)));
            fallback = Expression.AndAlso(
                Expression.Not(hasOrg),
                Expression.AndAlso(userPresent, Expression.Equal(createdBy, currentUser)));
        }

        return Expression.OrElse(bypassed, Expression.OrElse(inScope, fallback));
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
