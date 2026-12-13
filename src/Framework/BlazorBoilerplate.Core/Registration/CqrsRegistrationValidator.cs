using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.Core;

/// <summary>启动校验选项。</summary>
public sealed class CqrsRegistrationOptions
{
    /// <summary>
    /// 严格模式：Command/Query 缺失或重复 Handler 时启动失败。
    /// 宽松模式（默认）：缺失只产生警告（首次调用会抛出明确的 <see cref="HandlerNotFoundException"/>），
    /// 但重复注册在任何模式下都是错误。
    /// </summary>
    public bool Strict { get; set; }

    /// <summary>跳过校验的请求类型（例如由宿主以其它方式手动接管的请求）。</summary>
    public ISet<Type> IgnoredRequestTypes { get; } = new HashSet<Type>();
}

/// <summary>校验结果报告：包含全部错误与警告及修复提示。</summary>
public sealed class CqrsRegistrationReport
{
    public IReadOnlyList<string> Errors => _errors;
    public IReadOnlyList<string> Warnings => _warnings;
    public bool HasErrors => _errors.Count > 0;

    internal readonly List<string> _errors = [];
    internal readonly List<string> _warnings = [];
}

/// <summary>严格模式下校验失败抛出；<see cref="Errors"/> 包含全部问题。</summary>
public sealed class CqrsRegistrationException(IReadOnlyList<string> errors)
    : InvalidOperationException(
        $"CQRS 注册校验失败，共 {errors.Count} 个问题：\n - " + string.Join("\n - ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>启动校验入口扩展。</summary>
public static class CqrsRegistrationValidationExtensions
{
    /// <summary>
    /// 校验 CQRS 注册并返回报告；严格模式下存在错误时抛出 <see cref="CqrsRegistrationException"/>。
    /// 建议在宿主 <c>builder.Build()</c> 前调用。依赖可解析性校验请配合
    /// <c>UseDefaultServiceProvider(o =&gt; o.ValidateOnBuild = true)</c> 使用。
    /// </summary>
    public static CqrsRegistrationReport ValidateSmartCqrsRegistrations(
        this IServiceCollection services, Action<CqrsRegistrationOptions>? configure = null)
    {
        var options = new CqrsRegistrationOptions();
        configure?.Invoke(options);
        var report = CqrsRegistrationValidator.Validate(services, options);
        if (options.Strict && report.HasErrors)
            throw new CqrsRegistrationException(report.Errors);
        return report;
    }
}

/// <summary>
/// 纯 ServiceDescriptor 分析校验器：不构建容器、不解析实例，可在注册阶段立即执行。
/// </summary>
public static class CqrsRegistrationValidator
{
    public static CqrsRegistrationReport Validate(IServiceCollection services, CqrsRegistrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var report = new CqrsRegistrationReport();

        // 1) 收集全部 Command/Query Handler 注册（扫描 + 显式）。
        var handlerGroups = new Dictionary<Type, List<string>>();
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType is not { IsGenericType: true } serviceType)
                continue;
            var definition = serviceType.GetGenericTypeDefinition();
            if (definition != typeof(ICommandHandler<>) &&
                definition != typeof(ICommandHandler<,>) &&
                definition != typeof(IQueryHandler<,>))
                continue;

            var requestType = serviceType.GetGenericArguments()[0];
            if (options.IgnoredRequestTypes.Contains(requestType))
                continue;

            var impl = descriptor.ImplementationType ?? descriptor.ServiceType;
            var implAssembly = descriptor.ImplementationType?.Assembly.GetName().Name ?? "<factory>";
            if (!handlerGroups.TryGetValue(requestType, out var list))
                handlerGroups[requestType] = list = [];
            list.Add($"{impl.FullName} ({implAssembly})");
        }

        // 2) 重复注册：同一 Command/Query 出现多个不同实现。
        foreach (var (requestType, impls) in handlerGroups)
        {
            if (impls.Count <= 1)
                continue;
            report._errors.Add(
                $"请求 {requestType.FullName} 注册了 {impls.Count} 个 Handler：{string.Join("、", impls)}。" +
                "一个 Command/Query 只允许一个 Handler；若需要多方响应，请改用 INotification / IDomainEventHandler。");
        }

        // 3) 缺失检测：扫描程序集中定义的 Command/Query 必须有 Handler（严格=错误，宽松=警告）。
        var catalog = services.FirstOrDefault(d => d.ServiceType == typeof(SmartCqrsRegistrationCatalog))
            ?.ImplementationInstance as SmartCqrsRegistrationCatalog;
        var scannedAssemblies = catalog?.ScannedAssemblies ?? [];
        var knownRequests = handlerGroups.Keys.ToHashSet();

        foreach (var assembly in scannedAssemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type is { IsAbstract: true } or { IsInterface: true } || type.IsGenericTypeDefinition)
                    continue;
                if (!ImplementsRequest(type) || options.IgnoredRequestTypes.Contains(type) || knownRequests.Contains(type))
                    continue;

                var kind = CqrsRequestKind.IsCommand(type) ? "Command" : "Query";
                var message =
                    $"{kind} {type.FullName}（{assembly.GetName().Name}）没有任何 Handler。" +
                    "请确认 Handler 是实现对应接口的非抽象具体类，且与请求位于已扫描的程序集。";
                if (options.Strict)
                    report._errors.Add(message);
                else
                    report._warnings.Add(message + " 宽松模式下首次调用将抛出 HandlerNotFoundException。");
            }
        }

        // 4) Behavior 泛型约束：closed generic Behavior 的请求参数必须实现 IRequest&lt;&gt;。
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(IPipelineBehavior<,>) ||
                descriptor.ImplementationType is not { IsGenericTypeDefinition: false } implType)
                continue;
            var requestType = implType.GetGenericArguments()[0];
            if (!ImplementsRequest(requestType))
                report._errors.Add(
                    $"Behavior {implType.FullName} 的请求参数 {requestType.FullName} 未实现 IRequest&lt;TResult&gt;。" +
                    "请检查泛型闭包参数是否正确。");
        }

        return report;
    }

    private static bool ImplementsRequest(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>));
}

/// <summary>请求类别识别（供校验与 Behavior 共用）。</summary>
public static class CqrsRequestKind
{
    /// <summary>识别 Command（含无返回值 ICommand 与 ICommand&lt;T&gt;），排除 Query。</summary>
    public static bool IsCommand(Type type)
    {
        if (typeof(ICommand).IsAssignableFrom(type))
            return true;
        return type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>));
    }

    /// <summary>识别 Query。</summary>
    public static bool IsQuery(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>));
}
