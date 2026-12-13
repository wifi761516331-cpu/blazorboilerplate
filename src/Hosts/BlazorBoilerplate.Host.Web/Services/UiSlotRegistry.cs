using System.Reflection;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// 页面插槽注册表：具名 Widget Zone → 部件描述列表（融合 nopCommerce 与 Smartstore 设计）。
/// 支持多区域注册、Key 去重、Prepend/Append/Replace 放置模式、权限门控与模块来源追踪。
/// </summary>
public sealed class UiSlotRegistry : IUiSlotCollection
{
    private readonly object _lock = new();
    private readonly List<UiSlotEntry> _entries = [];

    /// <summary>注册表变更事件（模块装卸后触发，Slot 组件据此刷新）。</summary>
    public event Action? Changed;

    /// <summary>取指定插槽的组件类型（按 Order 升序，向后兼容）。</summary>
    public IReadOnlyList<Type> Get(string slotName) =>
        GetEntries(slotName).Select(e => e.ComponentType).ToArray();

    /// <summary>取指定插槽的完整部件注册项（按 Placement / Order 排序）。</summary>
    public IReadOnlyList<UiSlotEntry> GetEntries(string slotName)
    {
        lock (_lock)
        {
            return [.. _entries
                .Where(e => string.Equals(e.SlotName, slotName, StringComparison.Ordinal))
                .OrderBy(e => e.Order)];
        }
    }

    /// <summary>取所有已注册插槽部件（供管理后台「插槽部件」视图使用）。</summary>
    public IReadOnlyList<UiSlotEntry> GetAllEntries()
    {
        lock (_lock)
        {
            return [.. _entries
                .OrderBy(e => e.SlotName, StringComparer.Ordinal)
                .ThenBy(e => e.Order)];
        }
    }

    /// <summary>IUiSlotCollection 简写实现。</summary>
    void IUiSlotCollection.Add(string slotName, Type componentType, int order)
        => AddInternal(slotName, componentType, new UiSlotOptions { Order = order }, moduleId: null);

    /// <summary>IUiSlotCollection 完整元数据实现。</summary>
    void IUiSlotCollection.Add(string slotName, Type componentType, UiSlotOptions options)
        => AddInternal(slotName, componentType, options, moduleId: null);

    private void AddInternal(string slotName, Type componentType, UiSlotOptions options, string? moduleId)
    {
        if (string.IsNullOrWhiteSpace(slotName))
            return;

        var entry = new UiSlotEntry(
            SlotName: slotName,
            ComponentType: componentType,
            Order: options.Order,
            Key: options.Key,
            DisplayName: options.DisplayName,
            Description: options.Description,
            ModuleId: moduleId,
            Placement: options.Placement,
            RequiredPermission: options.RequiredPermission,
            HideInWidgetList: options.HideInWidgetList,
            ColSpan: Math.Clamp(options.ColSpan, 1, 12));

        var added = false;
        lock (_lock)
        {
            if (!_entries.Any(e =>
                    string.Equals(e.SlotName, entry.SlotName, StringComparison.Ordinal) &&
                    (e.ComponentType == entry.ComponentType ||
                     string.Equals(e.EffectiveKey, entry.EffectiveKey, StringComparison.OrdinalIgnoreCase))))
            {
                _entries.Add(entry);
                added = true;
            }
        }
        if (added)
            Changed?.Invoke();
    }

    /// <summary>
    /// 扫描程序集中的 IUiSlotContributor 实现并注册其插槽部件。
    /// 模块前端 RCL 加载后调用；同一程序集幂等。
    /// </summary>
    public void RegisterFromAssembly(Assembly assembly, string? moduleId = null)
    {
        var sourceAssembly = assembly.GetName().Name ?? assembly.FullName ?? "?";
        var collection = new AssemblyScopedCollection(this, sourceAssembly, moduleId ?? sourceAssembly);
        try
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

            var contributors = types
                .Where(t => t is { IsAbstract: false, IsInterface: false }
                         && typeof(IUiSlotContributor).IsAssignableFrom(t))
                .ToList();

            foreach (var t in contributors)
            {
                var contributor = (IUiSlotContributor)Activator.CreateInstance(t)!;
                contributor.Contribute(collection);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[UiSlotRegistry] 注册插槽失败：{sourceAssembly} — {ex.Message}");
        }
    }

    /// <summary>清空指定程序集（按名称）贡献的所有插槽组件（模块卸载时调用）。</summary>
    public void RemoveAssembly(string assemblyName)
    {
        var removed = 0;
        lock (_lock)
        {
            removed = _entries.RemoveAll(e =>
                string.Equals(e.ComponentType.Assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase));
        }
        if (removed > 0)
            Changed?.Invoke();
    }

    /// <summary>仅在指定来源程序集作用域内接受注册（记录来源模块，防止跨程序集注入）。</summary>
    private sealed class AssemblyScopedCollection(UiSlotRegistry owner, string sourceAssembly, string moduleId) : IUiSlotCollection
    {
        public void Add(string slotName, Type componentType, int order = 0)
            => Add(slotName, componentType, new UiSlotOptions { Order = order });

        public void Add(string slotName, Type componentType, UiSlotOptions options)
        {
            if (!string.Equals(componentType.Assembly.GetName().Name, sourceAssembly, StringComparison.OrdinalIgnoreCase))
                return;
            owner.AddInternal(slotName, componentType, options, moduleId);
        }
    }
}
