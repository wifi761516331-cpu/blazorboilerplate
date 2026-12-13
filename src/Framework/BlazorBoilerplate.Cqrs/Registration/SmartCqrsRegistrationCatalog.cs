using System.Reflection;

namespace BlazorBoilerplate.Cqrs;

/// <summary>单条 Handler 注册记录：仅类型元数据，不含任何 Scoped/Transient 实例。</summary>
public sealed record CqrsHandlerRegistration(Type ServiceType, Type ImplType, Assembly Assembly)
{
    public override string ToString() =>
        $"{ImplType.FullName} ({Assembly.GetName().Name}) -> {ServiceType.Name}";
}

/// <summary>
/// Handler 注册清单（Singleton）：由 <c>AddSmartCqrs</c> 注册阶段填充，
/// 供启动校验与诊断读取。只缓存 Type/Assembly 元数据，线程安全。
/// </summary>
public sealed class SmartCqrsRegistrationCatalog
{
    private readonly object _gate = new();
    private readonly List<CqrsHandlerRegistration> _registrations = [];

    /// <summary>本次注册扫描过的 Handler 程序集（已去重）。</summary>
    public IReadOnlyList<Assembly> ScannedAssemblies { get; private set; } = [];

    /// <summary>扫描登记的 Handler 注册记录快照。</summary>
    public IReadOnlyList<CqrsHandlerRegistration> Registrations
    {
        get
        {
            lock (_gate)
                return _registrations.ToArray();
        }
    }

    internal void Record(IReadOnlyList<Assembly> assemblies, IEnumerable<(Type ServiceType, Type ImplType)> registrations)
    {
        lock (_gate)
        {
            ScannedAssemblies = assemblies.ToArray();
            _registrations.Clear();
            foreach (var (serviceType, implType) in registrations)
                _registrations.Add(new CqrsHandlerRegistration(serviceType, implType, implType.Assembly));
        }
    }
}
