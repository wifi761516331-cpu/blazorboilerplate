using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BlazorBoilerplate.Core;

/// <summary>CQRS 选项：一次性配置 Handler 程序集与可选 Behavior。</summary>
public sealed class SmartCqrsOptions
{
    public IList<Assembly> HandlerAssemblies { get; } = new List<Assembly>();

    public bool UseTransactions { get; set; } = true;

    /// <summary>启用请求校验管道（DataAnnotations + IRequestValidator&lt;T&gt;），默认开启。</summary>
    public bool UseValidation { get; set; } = true;

    public bool UseRetry { get; set; }

    public bool UseIdempotency { get; set; }

    public bool UseAuthorization { get; set; }

    public bool UseAuditing { get; set; }

    public bool UseCaching { get; set; }

    /// <summary>启用通用请求执行上下文（AsyncLocal 流动，嵌套调用自动创建子上下文）。</summary>
    public bool UseRequestContext { get; set; }

    /// <summary>启用通用诊断扩展点（ICqrsDiagnosticsObserver 回调，默认吞掉回调异常）。</summary>
    public bool UseDiagnostics { get; set; }

    /// <summary>注册完成后立即执行 Handler 注册校验（失败抛 CqrsRegistrationException）。</summary>
    public bool ValidateRegistrations { get; set; }

    /// <summary>配合 ValidateRegistrations 使用的严格模式：缺失 Handler 也算错误。</summary>
    public bool ValidationStrict { get; set; }
}

/// <summary>CQRS 注册扩展：扫描程序集自动注册 Handler / 域事件处理器 / 行为管线。</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册 CQRS 内核（兼容既有调用）：日志 → 事务 → 模块自定义 Behavior。
    /// </summary>
    public static IServiceCollection AddSmartCqrs(this IServiceCollection services, params Assembly[] handlerAssemblies)
    {
        RegisterCore(services);
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(LoggingPipelineBehavior<,>)));
        services.AddSmartCqrsValidation();
        services.AddSmartCqrsTransaction();
        ScanHandlers(services, handlerAssemblies);
        return services;
    }

    /// <summary>
    /// V2.0 推荐入口：按固定顺序注册日志与所有启用的可选 Behavior。
    /// 顺序：Logging → Retry → Idempotency → Authorization → Audit → Caching → Transaction。
    /// </summary>
    public static IServiceCollection AddSmartCqrs(this IServiceCollection services, Action<SmartCqrsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var options = new SmartCqrsOptions();
        configure(options);
        RegisterCore(services);

        // 顺序即嵌套层级（先注册 = 最外层）：请求上下文 → 日志 → 重试 → 幂等 → 授权 → 审计 → 缓存 → 事务。
        if (options.UseRequestContext)
            services.AddSmartCqrsRequestContext();
        if (options.UseDiagnostics)
            services.AddSmartCqrsDiagnostics();

        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(LoggingPipelineBehavior<,>)));

        if (options.UseValidation)
            services.AddSmartCqrsValidation();
        if (options.UseRetry)
            services.AddSmartCqrsRetry();
        if (options.UseIdempotency)
            services.AddSmartCqrsIdempotency();
        if (options.UseAuthorization)
            services.AddSmartCqrsAuthorization();
        if (options.UseAuditing)
            services.AddSmartCqrsAuditing();
        if (options.UseCaching)
            services.AddSmartCqrsCaching();
        if (options.UseTransactions)
            services.AddSmartCqrsTransaction();

        ScanHandlers(services, options.HandlerAssemblies.ToArray());

        if (options.ValidateRegistrations)
            services.ValidateSmartCqrsRegistrations(o => o.Strict = options.ValidationStrict);
        return services;
    }

    /// <summary>独立注册请求校验 Behavior（DataAnnotations + IRequestValidator&lt;T&gt;）。</summary>
    public static IServiceCollection AddSmartCqrsValidation(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>)));
        return services;
    }

    /// <summary>独立注册事务 Behavior；具体 ITransactionManager 由使用方注册。</summary>
    public static IServiceCollection AddSmartCqrsTransaction(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(TransactionBehavior<,>)));
        return services;
    }

    /// <summary>AddSmartCqrsTransaction 的复数别名，便于按任务书命名发现。</summary>
    public static IServiceCollection AddSmartCqrsTransactions(this IServiceCollection services) =>
        services.AddSmartCqrsTransaction();

    /// <summary>授权扩展：IAuthorizationService 由使用方注册；未注册时 Behavior 直通。</summary>
    public static IServiceCollection AddSmartCqrsAuthorization(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(AuthorizationBehavior<,>)));
        return services;
    }

    /// <summary>缓存扩展：ICacheProvider 由使用方注册；默认键策略可覆盖。</summary>
    public static IServiceCollection AddSmartCqrsCaching(this IServiceCollection services)
    {
        services.TryAddSingleton<ICacheKeyPolicy, DefaultCacheKeyPolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(CachingBehavior<,>)));
        return services;
    }

    /// <summary>审计扩展：IAuditWriter 由使用方注册；失败策略默认抛出。</summary>
    public static IServiceCollection AddSmartCqrsAuditing(this IServiceCollection services)
    {
        services.TryAddSingleton(new AuditOptions());
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(AuditBehavior<,>)));
        return services;
    }

    /// <summary>幂等扩展：IIdempotencyStore 由使用方注册；必须提供原子占位。</summary>
    public static IServiceCollection AddSmartCqrsIdempotency(this IServiceCollection services)
    {
        services.TryAddSingleton(new IdempotencyOptions());
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(IdempotencyBehavior<,>)));
        return services;
    }

    /// <summary>重试扩展：IRetryPolicy 由使用方注册；未注册时 Behavior 直通。</summary>
    public static IServiceCollection AddSmartCqrsRetry(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(RetryBehavior<,>)));
        return services;
    }

    /// <summary>
    /// 诊断扩展：发布 RequestStarted/Completed/Failed、事件派发与事务提交事件。
    /// 观察者由使用方注册（建议 Singleton）；回调异常默认吞掉。需在 AddSmartCqrs 之前调用
    /// （或使用 options.UseDiagnostics）才能处于管线最外层。
    /// </summary>
    public static IServiceCollection AddSmartCqrsDiagnostics(this IServiceCollection services)
    {
        services.TryAddSingleton(new CqrsDiagnosticsOptions());
        services.TryAddScoped<CqrsDiagnosticsPublisher>();
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(DiagnosticsBehavior<,>)));
        return services;
    }

    /// <summary>
    /// 请求上下文扩展：AsyncLocal 流动、嵌套调用创建子上下文。
    /// 需要在 AddSmartCqrs 之前调用（或使用 options.UseRequestContext）才能处于管线最外层。
    /// </summary>
    public static IServiceCollection AddSmartCqrsRequestContext(this IServiceCollection services)
    {
        services.TryAddSingleton<RequestContextOptions>();
        services.TryAddSingleton<IRequestContextAccessor, RequestContextAccessor>();
        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(RequestContextBehavior<,>)));
        return services;
    }

    private static void RegisterCore(IServiceCollection services)
    {
        // 调度器默认 Scoped；不得注册为 Singleton（其内部解析 Scoped Handler）。
        services.TryAddScoped<IDispatcher, Dispatcher>();
        // Collector 协调流程按事件运行时类型派发，不要求调用方改 IDispatcher 泛型 API。
        services.TryAddScoped<IDomainEventDispatcher>(sp => (IDomainEventDispatcher)sp.GetRequiredService<IDispatcher>());
        // 事件收集器与工作单元/事务 Scope 匹配：默认 Scoped（每次请求一个干净实例）。
        services.TryAddScoped<IDomainEventCollector, DomainEventCollector>();
        services.TryAddSingleton(new DomainEventDispatchOptions());
        // 注册清单：仅类型元数据，供启动校验与诊断读取。
        services.TryAddSingleton(new SmartCqrsRegistrationCatalog());
    }

    private static void ScanHandlers(IServiceCollection services, IEnumerable<Assembly> handlerAssemblies)
    {
        var assemblies = handlerAssemblies.Distinct().ToArray();

        // TryAddEnumerable 按 (serviceType, implType) 去重，重复扫描同一程序集不会产生多个 Handler。
        var registrations = new List<(Type ServiceType, Type ImplType)>();
        foreach (var asm in assemblies)
        {
            foreach (var type in asm.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false }))
            {
                foreach (var iface in type.GetInterfaces())
                {
                    var isHandler = iface.IsGenericType &&
                                    (iface.GetGenericTypeDefinition() == typeof(ICommandHandler<>) ||
                                     iface.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) ||
                                     iface.GetGenericTypeDefinition() == typeof(IQueryHandler<,>) ||
                                     iface.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>) ||
                                     iface.GetGenericTypeDefinition() == typeof(INotificationHandler<>));
                    if (isHandler)
                    {
                        services.TryAddEnumerable(ServiceDescriptor.Transient(iface, type));
                        registrations.Add((iface, type));
                    }
                }
            }
        }

        // 登记注册清单供启动校验与诊断读取（只含类型元数据）。
        var catalog = services
            .Where(d => d.ServiceType == typeof(SmartCqrsRegistrationCatalog) && d.ImplementationInstance is not null)
            .Select(d => (SmartCqrsRegistrationCatalog)d.ImplementationInstance!)
            .FirstOrDefault() ?? new SmartCqrsRegistrationCatalog();
        catalog.Record(assemblies, registrations);
    }
}
