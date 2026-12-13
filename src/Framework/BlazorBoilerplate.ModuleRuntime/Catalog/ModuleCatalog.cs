using System.Text.Json;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>模块描述符：manifest + 所在目录 + 运行态。</summary>
public sealed class ModuleDescriptor
{
    public required ModuleManifest Manifest { get; init; }
    public required string Directory { get; init; }
    public ModuleState State { get; set; } = ModuleState.Discovered;
    public string? Error { get; set; }

    public override string ToString() => $"{Manifest.Id}@{Manifest.Version} [{State}]";
}

/// <summary>
/// 模块目录：扫描模块包根目录下的 manifest.json，做缺失依赖/循环依赖校验，并给出确定性加载顺序
/// （nopCommerce 风格：依赖优先 → DisplayOrder → Id）。
/// </summary>
public sealed class ModuleCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly object _lock = new();
    private readonly List<ModuleDescriptor> _modules = [];

    /// <summary>模块安装根目录（modules/installed）。</summary>
    public string RootDirectory { get; private set; } = "";

    public IReadOnlyList<ModuleDescriptor> Modules
    {
        get { lock (_lock) { return [.. _modules]; } }
    }

    /// <summary>扫描模块根目录。布局：{root}/{moduleId}/{version}/manifest.json。</summary>
    public static ModuleCatalog Discover(string root, Action<string>? log = null)
    {
        var catalog = new ModuleCatalog { RootDirectory = root };
        catalog.Rescan(log);
        return catalog;
    }

    /// <summary>重新扫描模块根目录：热发现新放入或新上传的模块包（已加载模块状态不受影响）。返回新增模块数。</summary>
    public int Rescan(Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(RootDirectory) || !Directory.Exists(RootDirectory))
        {
            log?.Invoke($"模块根目录不存在：{RootDirectory}");
            return 0;
        }

        var added = 0;
        lock (_lock)
        {
            foreach (var versionDir in Directory.EnumerateDirectories(RootDirectory, "*", SearchOption.AllDirectories))
            {
                var manifestPath = Path.Combine(versionDir, "manifest.json");
                if (!File.Exists(manifestPath))
                    continue;

                try
                {
                    var manifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(manifestPath), JsonOptions);
                    if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
                    {
                        log?.Invoke($"跳过无效 manifest：{manifestPath}");
                        continue;
                    }

                    var existing = _modules.FirstOrDefault(m =>
                        string.Equals(m.Manifest.Id, manifest.Id, StringComparison.OrdinalIgnoreCase));

                    if (existing is null)
                    {
                        _modules.Add(new ModuleDescriptor
                        {
                            Manifest = manifest,
                            Directory = versionDir,
                            State = ModuleState.Discovered
                        });
                        added++;
                    }
                    else if (existing.State is ModuleState.Discovered or ModuleState.Installed or ModuleState.Failed
                             && !string.Equals(existing.Directory, versionDir, StringComparison.OrdinalIgnoreCase))
                    {
                        // 未加载模块发现新版本目录时，刷新描述符指向新版本
                        var idx = _modules.IndexOf(existing);
                        _modules[idx] = new ModuleDescriptor
                        {
                            Manifest = manifest,
                            Directory = versionDir,
                            State = ModuleState.Installed
                        };
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"manifest 解析失败 {manifestPath}：{ex.Message}");
                }
            }
        }

        return added;
    }

    /// <summary>统计某模块在安装目录下存在的版本数。</summary>
    public int CountVersions(string id)
    {
        if (string.IsNullOrWhiteSpace(RootDirectory))
            return 1;
        var moduleRoot = Path.Combine(RootDirectory, id);
        if (!Directory.Exists(moduleRoot))
            return 1;
        return Math.Max(1, Directory.EnumerateDirectories(moduleRoot)
            .Count(d => File.Exists(Path.Combine(d, "manifest.json"))));
    }

    public ModuleDescriptor? Find(string id)
    {
        lock (_lock)
        {
            return _modules.FirstOrDefault(m => string.Equals(m.Manifest.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>确定性加载顺序：依赖优先 → DisplayOrder → Id。校验缺失依赖与循环依赖。</summary>
    public (List<ModuleDescriptor> Order, List<string> Errors) ResolveOrder()
    {
        var errors = new List<string>();

        var byId = _modules.ToDictionary(m => m.Manifest.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var module in _modules)
        {
            foreach (var dep in module.Manifest.Dependencies)
            {
                if (!byId.ContainsKey(dep))
                    errors.Add($"模块 {module.Manifest.Id} 缺失依赖：{dep}");
            }
        }

        var sorted = new List<ModuleDescriptor>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(ModuleDescriptor module)
        {
            if (visited.Contains(module.Manifest.Id))
                return;
            if (!visiting.Add(module.Manifest.Id))
            {
                errors.Add($"检测到循环依赖：{module.Manifest.Id}");
                return;
            }

            foreach (var dep in module.Manifest.Dependencies)
            {
                if (byId.TryGetValue(dep, out var depModule))
                    Visit(depModule);
            }

            visiting.Remove(module.Manifest.Id);
            visited.Add(module.Manifest.Id);
            sorted.Add(module);
        }

        foreach (var module in _modules
                     .OrderBy(m => m.Manifest.DisplayOrder)
                     .ThenBy(m => m.Manifest.Id, StringComparer.OrdinalIgnoreCase))
        {
            Visit(module);
        }

        return (sorted, errors);
    }
}
