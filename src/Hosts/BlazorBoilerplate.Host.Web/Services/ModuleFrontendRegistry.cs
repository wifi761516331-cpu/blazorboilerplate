using System.Reflection;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// 页面权限动态表（SSR 守卫数据源）：路径 → 权限码。
/// 启动期由宿主 + 模块 RouteProvider 填充；模块前端<b>运行期装卸</b>时由
/// <see cref="ModuleFrontendLoader"/> 增删对应程序集声明的规则（按来源程序集回收）。
/// </summary>
public sealed class DynamicPagePermissions
{
    private sealed record Rule(string Path, string Permission, string SourceAssembly);

    private readonly object _lock = new();
    private readonly List<Rule> _rules = [];

    /// <summary>追加权限规则（幂等：同路径同权限同来源不重复）。</summary>
    public void AddRules(string sourceAssembly, IEnumerable<PagePermissionRule> rules)
    {
        lock (_lock)
        {
            foreach (var r in rules)
            {
                var path = r.Path.TrimEnd('/');
                if (_rules.Any(x => x.Path == path && x.SourceAssembly == sourceAssembly))
                    continue;
                // 后注册覆盖先注册（模块可覆盖宿主同名路径规则）
                _rules.RemoveAll(x => x.Path == path);
                _rules.Add(new Rule(path, r.Permission, sourceAssembly));
            }
        }
    }

    /// <summary>按来源程序集回收规则（模块前端卸载时调用）。</summary>
    public void RemoveAssembly(string assemblyName)
    {
        lock (_lock)
        {
            _rules.RemoveAll(r => r.SourceAssembly == assemblyName);
        }
    }

    /// <summary>查询路径权限（大小写不敏感，忽略尾部斜杠；逐段回退匹配：
    /// /menus/abc 依次尝试 /menus/abc → /menus → /，命中即返回，模块声明一次即覆盖其子页）。</summary>
    public bool TryGet(string path, out string permission)
    {
        lock (_lock)
        {
            var normalized = path.TrimEnd('/');
            if (normalized.Length == 0) normalized = "/";
            var rule = _rules.FirstOrDefault(r => r.Path.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (rule is null)
            {
                // 逐段回退：去尾段找父路径规则（/menus/abc → /menus → /）
                var idx = normalized.Length;
                while ((idx = normalized.LastIndexOf('/', idx - 1)) > 0)
                {
                    rule = _rules.FirstOrDefault(r => r.Path.Equals(normalized[..idx], StringComparison.OrdinalIgnoreCase));
                    if (rule is not null) break;
                }
            }
            permission = rule?.Permission ?? "";
            return rule is not null;
        }
    }
}

/// <summary>
/// 模块前端程序集注册表：Router 的 AdditionalAssemblies 数据源。
/// Version 递增 + Changed 事件驱动 Routes 组件整体重渲染（@key），实现"模块安装后页面即时出现/卸载后即时下线"。
/// 按 moduleId 追踪注册，支持运行期按模块装卸（B4.5 热刷新）。
/// </summary>
public sealed class ModuleFrontendRegistry
{
    private readonly List<Assembly> _assemblies = [];
    private Assembly[] _snapshot = [];
    private readonly Dictionary<string, Assembly> _byModule = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>当前已注册的模块前端程序集（每次变更生成新数组引用，供 Router 原地更新路由表而不销毁布局）。</summary>
    public IReadOnlyList<Assembly> Assemblies => _snapshot;

    /// <summary>版本号（每次变更 +1，作为 Routes 的 @key 强制重建路由表）。</summary>
    public int Version { get; private set; }

    /// <summary>程序集集合变更事件。</summary>
    public event Action? Changed;

    /// <summary>注册模块前端程序集（幂等：同模块 / 同程序集名不重复）。</summary>
    public void Add(string moduleId, Assembly assembly)
    {
        bool changed;
        lock (_assemblies)
        {
            if (_byModule.ContainsKey(moduleId) ||
                _assemblies.Any(a => a.GetName().Name == assembly.GetName().Name))
                return;

            _byModule[moduleId] = assembly;
            _assemblies.Add(assembly);
            _snapshot = [.. _assemblies];
            Version++;
            changed = true;
        }

        if (changed)
            Changed?.Invoke();
    }

    /// <summary>按模块 Id 移除（运行期卸载：程序集不真正卸载（非 collectible ALC），仅页面/插槽/权限下线）。</summary>
    public bool RemoveByModule(string moduleId)
    {
        lock (_assemblies)
        {
            if (!_byModule.Remove(moduleId, out var assembly))
                return false;

            _assemblies.Remove(assembly);
            _snapshot = [.. _assemblies];
            Version++;
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>通知订阅方（如侧边栏菜单）刷新，即使模块无前端程序集也生效。</summary>
    public void NotifyChanged()
    {
        lock (_assemblies)
        {
            Version++;
        }

        Changed?.Invoke();
    }

    /// <summary>查模块 Id 对应的已注册程序集。</summary>
    public Assembly? FindByModule(string moduleId)
    {
        lock (_assemblies)
        {
            return _byModule.TryGetValue(moduleId, out var asm) ? asm : null;
        }
    }
}
