using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.AspNetCore.Components;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Services;

public sealed record ClientSlotItem(
    string SlotName,
    string ComponentTypeName,
    int Order,
    string? Key = null,
    string? DisplayName = null,
    string? Description = null,
    string? ModuleId = null,
    int Placement = 0,
    string? RequiredPermission = null,
    bool HideInWidgetList = false,
    int ColSpan = 12);

public sealed record ClientModuleDescriptor(
    string ModuleId,
    string Version,
    string AssemblyFileName,
    PagePermissionItem[] PagePermissions,
    ClientSlotItem[]? Slots = null,
    string? FileHash = null);

public sealed record PagePermissionItem(string Path, string Permission);

public sealed record ClientModuleManifest(
    string ManifestHash,
    string[] SharedAssemblies,
    ClientModuleDescriptor[] Modules);

/// <summary>
/// WASM 端动态模块前端目录（参考 blazorboilerplate ClientModuleCatalog）：
/// 启动期拉取 /_modules/client/manifest.json，按需下载共享契约 DLL 与各模块 *.Web.dll，
/// 经 AssemblyLoadContext.Default.LoadFromStream 载入 WASM 运行时，自动注册路由与页面权限。
/// </summary>
public sealed class ClientModuleCatalog(HttpClient http) : IModuleFrontendControl
{
    private readonly List<Assembly> _assemblies = [];
    private Assembly[] _snapshot = [];
    private readonly Dictionary<string, Assembly> _loadedByModule = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _pagePermissions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _modulePermissionPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<UiSlotEntry>> _moduleSlots = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UiSlotEntry> _coreSlots = [];
    private readonly HashSet<string> _loadedShared = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Assembly> Assemblies => _snapshot;
    public int Version { get; private set; }
    public event Action? Changed;

    private void EnsureCoreSlotsLoaded()
    {
        if (_coreSlots.Count > 0) return;
        var collector = new CoreSlotCollector(_coreSlots);
        foreach (var t in typeof(ClientRoutes).Assembly.GetTypes()
                     .Where(t => typeof(IUiSlotContributor).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }))
        {
            try { ((IUiSlotContributor)Activator.CreateInstance(t)!).Contribute(collector); }
            catch { }
        }
    }

    private sealed class CoreSlotCollector(List<UiSlotEntry> target) : IUiSlotCollection
    {
        public void Add(string slotName, Type componentType, int order = 0)
            => Add(slotName, componentType, new UiSlotOptions { Order = order });

        public void Add(string slotName, Type componentType, UiSlotOptions options)
        {
            if (string.IsNullOrWhiteSpace(slotName)) return;
            target.Add(new UiSlotEntry(
                SlotName: slotName,
                ComponentType: componentType,
                Order: options.Order,
                Key: options.Key,
                DisplayName: options.DisplayName,
                Description: options.Description,
                ModuleId: "core",
                Placement: options.Placement,
                RequiredPermission: options.RequiredPermission,
                HideInWidgetList: options.HideInWidgetList,
                ColSpan: Math.Clamp(options.ColSpan, 1, 12)));
        }
    }

    public async Task PreloadAsync(CancellationToken ct = default)
    {
        EnsureCoreSlotsLoaded();
        try
        {
            var manifest = await http.GetFromJsonAsync<ClientModuleManifest>("_modules/client/manifest.json", ct);
            if (manifest is null)
                return;

            // 1. 先加载共享契约程序集（如 BlazorBoilerplate.Abstractions.dll），确保模块页面调用 HasPermission 等正常解析
            foreach (var shared in manifest.SharedAssemblies)
            {
                if (_loadedShared.Contains(shared))
                    continue;
                if (await LoadFromUrlAsync($"_modules/client/shared/{Uri.EscapeDataString(shared)}", ct) is not null)
                    _loadedShared.Add(shared);
            }

            // 2. 清理服务端已卸载的残留模块程序集与插槽
            var activeIds = manifest.Modules.Select(m => m.ModuleId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var staleId in _loadedByModule.Keys.Where(id => !activeIds.Contains(id)).ToList())
            {
                if (_loadedByModule.Remove(staleId, out var staleAsm))
                    _assemblies.Remove(staleAsm);
                _moduleSlots.Remove(staleId);
            }

            // 3. 加载全部已激活模块的前端 RCL 程序集
            _pagePermissions.Clear();
            _modulePermissionPaths.Clear();
            _pagePermissions["/modules"] = "Modules.Manage";
            foreach (var mod in manifest.Modules)
            {
                var paths = new List<string>(mod.PagePermissions.Length);
                foreach (var rule in mod.PagePermissions)
                {
                    var normalized = NormalizePath(rule.Path);
                    _pagePermissions[normalized] = rule.Permission;
                    paths.Add(normalized);
                }
                _modulePermissionPaths[mod.ModuleId] = paths;

                Assembly? asm;
                if (!_loadedByModule.TryGetValue(mod.ModuleId, out asm))
                {
                    var verQuery = string.IsNullOrWhiteSpace(mod.FileHash) ? "" : $"?v={Uri.EscapeDataString(mod.FileHash)}";
                    var url = $"_modules/client/{Uri.EscapeDataString(mod.ModuleId)}/{Uri.EscapeDataString(mod.Version)}/{Uri.EscapeDataString(mod.AssemblyFileName)}{verQuery}";
                    asm = await LoadFromUrlAsync(url, ct);
                    if (asm is not null)
                    {
                        _loadedByModule[mod.ModuleId] = asm;
                        if (!_assemblies.Contains(asm))
                            _assemblies.Add(asm);
                    }
                }

                if (asm is not null && mod.Slots is { Length: > 0 })
                {
                    var resolved = new List<UiSlotEntry>();
                    foreach (var s in mod.Slots)
                    {
                        var compType = asm.GetType(s.ComponentTypeName);
                        if (compType is not null)
                        {
                            resolved.Add(new UiSlotEntry(
                                SlotName: s.SlotName,
                                ComponentType: compType,
                                Order: s.Order,
                                Key: s.Key,
                                DisplayName: s.DisplayName,
                                Description: s.Description,
                                ModuleId: s.ModuleId ?? mod.ModuleId,
                                Placement: (UiSlotPlacement)s.Placement,
                                RequiredPermission: s.RequiredPermission,
                                HideInWidgetList: s.HideInWidgetList,
                                ColSpan: Math.Clamp(s.ColSpan, 1, 12)));
                        }
                    }
                    _moduleSlots[mod.ModuleId] = resolved;
                }
                else
                {
                    _moduleSlots.Remove(mod.ModuleId);
                }
            }

            _snapshot = [.. _assemblies];
            Version++;
            Changed?.Invoke();
        }
        catch
        {
            // 离线或服务端未就绪时保持已有状态
        }
    }

    public async Task<bool> LoadOneAsync(string moduleId, CancellationToken ct = default)
    {
        try
        {
            await http.PostAsync($"_modules/client/{Uri.EscapeDataString(moduleId)}/load", null, ct);
            await PreloadAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> UnloadOneAsync(string moduleId, CancellationToken ct = default)
    {
        try
        {
            // 先本地移除程序集、插槽与页面权限并立即通知侧边栏/路由局部刷新，无需额外再拉一遍 manifest.json
            if (_loadedByModule.Remove(moduleId, out var asm))
                _assemblies.Remove(asm);
            _moduleSlots.Remove(moduleId);
            if (_modulePermissionPaths.Remove(moduleId, out var paths))
            {
                foreach (var p in paths)
                    _pagePermissions.Remove(p);
            }
            _snapshot = [.. _assemblies];
            Version++;
            Changed?.Invoke();

            await http.PostAsync($"_modules/client/{Uri.EscapeDataString(moduleId)}/unload", null, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryGetPagePermission(string path, out string permission)
    {
        var normalized = NormalizePath(path);
        if (_pagePermissions.TryGetValue(normalized, out permission!))
            return true;

        var idx = normalized.Length;
        while ((idx = normalized.LastIndexOf('/', idx - 1)) > 0)
        {
            if (_pagePermissions.TryGetValue(normalized[..idx], out permission!))
                return true;
        }

        permission = "";
        return false;
    }

    public IReadOnlyList<Type> GetSlotComponents(string slotName) =>
        GetSlotEntries(slotName).Select(x => x.ComponentType).ToArray();

    public IReadOnlyList<UiSlotEntry> GetSlotEntries(string slotName)
    {
        EnsureCoreSlotsLoaded();
        return _coreSlots
            .Concat(_moduleSlots.Values.SelectMany(list => list))
            .Where(x => string.Equals(x.SlotName, slotName, StringComparison.Ordinal))
            .OrderBy(x => x.Order)
            .ToArray();
    }

    public IReadOnlyList<UiSlotEntry> GetAllSlotEntries()
    {
        EnsureCoreSlotsLoaded();
        return _coreSlots
            .Concat(_moduleSlots.Values.SelectMany(list => list))
            .OrderBy(x => x.SlotName, StringComparer.Ordinal)
            .ThenBy(x => x.Order)
            .ToArray();
    }

    private async Task<Assembly?> LoadFromUrlAsync(string url, CancellationToken ct)
    {
        try
        {
            var bytes = await http.GetByteArrayAsync(url, ct);
            using var ms = new MemoryStream(bytes);
            return AssemblyLoadContext.Default.LoadFromStream(ms);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizePath(string path)
    {
        var p = (path ?? "/").Split('?', '#')[0].TrimEnd('/');
        return p.Length == 0 ? "/" : p;
    }
}

