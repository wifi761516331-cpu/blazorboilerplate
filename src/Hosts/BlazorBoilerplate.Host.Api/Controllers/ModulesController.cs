using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.Host.Api.Auth;
using BlazorBoilerplate.ModuleRuntime;
using BlazorBoilerplate.Persistence;

namespace BlazorBoilerplate.Host.Api.Controllers;

/// <summary>
/// 模块中心管理 API（融合 Smartstore 配置/分组 与 blazorboilerplate 热装卸/重扫/上传/依赖图/审计）：
/// 列表 / 加载图 / 热重扫 / 批量加载 / 上传 zip 包 / 动态装卸 / 生命周期审计。
/// </summary>
[ApiController]
[Route("api/modules")]
public sealed class ModulesController : ControllerBase
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly ModuleRuntimeHost _runtime;
    private readonly ApplicationPartManager _partManager;
    private readonly IActionDescriptorCollectionProvider _descriptorProvider;
    private readonly ModuleAuditLog _audit;
    private readonly ISettingsService _settings;
    private readonly IHostEnvironment _env;
    private readonly IClusterModuleSync? _clusterSync;

    public ModulesController(
        ModuleRuntimeHost runtime,
        ApplicationPartManager partManager,
        IActionDescriptorCollectionProvider descriptorProvider,
        ModuleAuditLog audit,
        ISettingsService settings,
        IHostEnvironment env,
        IClusterModuleSync? clusterSync = null)
    {
        _runtime = runtime;
        _partManager = partManager;
        _descriptorProvider = descriptorProvider;
        _audit = audit;
        _settings = settings;
        _env = env;
        _clusterSync = clusterSync;
    }

    private string CurrentActor => User.Identity?.Name ?? "anonymous";

    /// <summary>诊断：MVC ActionDescriptor 缓存状态。</summary>
    [HttpGet("debug/actions")]
    [RequirePermission("Modules.Manage")]
    public IActionResult DebugActions()
    {
        var actions = _descriptorProvider.ActionDescriptors.Items;
        var helloActions = actions
            .Where(a => a.AttributeRouteInfo?.Template?.StartsWith("api/hello") == true)
            .Select(a => $"{a.DisplayName} [{a.AttributeRouteInfo?.Template}]")
            .ToArray();
        return Ok(new
        {
            totalActions = actions.Count,
            helloActions,
            parts = _partManager.ApplicationParts.Select(p => p.Name).ToArray()
        });
    }

    /// <summary>全部已发现模块（含完整元信息、权限点、版本数与配置路由）。</summary>
    [HttpGet]
    [RequirePermission]
    public IActionResult List() => Ok(new
    {
        modules = _runtime.Catalog.Modules.Select(m =>
        {
            var loaded = _runtime.Loaded.TryGetValue(m.Manifest.Id, out var loadedModule);
            var configRoute = loaded && loadedModule?.Instance is IConfigurable configurable
                ? configurable.ConfigurationRoute
                : null;
            return new
            {
                m.Manifest.Id,
                m.Manifest.DisplayName,
                m.Manifest.Version,
                m.Manifest.Publisher,
                m.Manifest.Description,
                m.Manifest.DisplayOrder,
                m.Manifest.IsEssential,
                m.Manifest.Dependencies,
                permissions = m.Manifest.Permissions.Select(p => new { p.Key, p.Name }).ToArray(),
                m.Manifest.FrontendAssembly,
                configurationRoute = configRoute,
                hasSettings = m.Manifest.Settings.Length > 0,
                settingCount = m.Manifest.Settings.Length,
                versionCount = _runtime.Catalog.CountVersions(m.Manifest.Id),
                state = m.State.ToString(),
                error = m.Error,
                loaded
            };
        }),
        loadedOrder = _runtime.Loaded.Keys.ToArray()
    });

    /// <summary>加载顺序与依赖图诊断（缺失依赖 / 循环依赖）。</summary>
    [HttpGet("load-graph")]
    [RequirePermission]
    public IActionResult LoadGraph()
    {
        var (ordered, errors) = _runtime.Catalog.ResolveOrder();
        return Ok(new
        {
            isValid = errors.Count == 0,
            order = ordered.Select(m => m.Manifest.Id).ToArray(),
            errors
        });
    }

    /// <summary>重新扫描模块安装目录（发现手工放入的新模块包，无需重启宿主）。</summary>
    [HttpPost("rescan")]
    [RequirePermission("Modules.Manage")]
    public IActionResult Rescan()
    {
        var added = _runtime.Catalog.Rescan();
        _audit.Record("Rescan", "*", "-", CurrentActor, true, $"发现 {added} 个新模块");
        return Ok(new { added, total = _runtime.Catalog.Modules.Count, message = added > 0 ? $"新发现 {added} 个模块" : "未发现新模块" });
    }

    /// <summary>按拓扑依赖顺序一键加载全部未运行模块（单个失败不阻断其余）。</summary>
    [HttpPost("load-all")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> LoadAll(CancellationToken ct)
    {
        var (ordered, _) = _runtime.Catalog.ResolveOrder();
        var loadedIds = new List<string>();
        var failed = new List<string>();

        foreach (var descriptor in ordered)
        {
            if (_runtime.Loaded.ContainsKey(descriptor.Manifest.Id))
                continue;
            try
            {
                var loaded = _runtime.Load(descriptor, null, _partManager);
                await _runtime.StartAsync(loaded, ct);
                loadedIds.Add(descriptor.Manifest.Id);
                _audit.Record("Load", descriptor.Manifest.Id, descriptor.Manifest.Version, CurrentActor, true, "批量加载成功");
                if (_clusterSync is { IsClusterEnabled: true })
                    await _clusterSync.PublishLifecycleAsync(ClusterModuleSyncAction.Load, descriptor.Manifest.Id, descriptor.Manifest.Version, ct);
            }
            catch (Exception ex)
            {
                descriptor.State = ModuleState.Failed;
                descriptor.Error = ex.Message;
                failed.Add($"{descriptor.Manifest.Id}: {ex.Message}");
                _audit.Record("Load", descriptor.Manifest.Id, descriptor.Manifest.Version, CurrentActor, false, ex.Message);
            }
        }

        return Ok(new
        {
            loadedIds,
            failed,
            message = loadedIds.Count > 0
                ? $"已加载 {loadedIds.Count} 个模块" + (failed.Count > 0 ? $"，{failed.Count} 个失败" : "")
                : (failed.Count > 0 ? $"{failed.Count} 个模块加载失败" : "全部模块均已处于运行状态")
        });
    }

    /// <summary>上传模块包（.zip）：路径穿越防护 → manifest 与契约校验 → 解压落盘 → 目录刷新。</summary>
    [HttpPost("upload")]
    [RequirePermission("Modules.Manage")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? package, CancellationToken ct)
    {
        if (package is null || package.Length == 0)
            return BadRequest(new { message = "请选择要上传的 .zip 模块包" });
        if (!package.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "仅支持 .zip 格式的模块包" });

        await using var ms = new MemoryStream();
        await package.CopyToAsync(ms, ct);
        ms.Position = 0;

        try
        {
            ModuleManifest? manifest;
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true))
            {
                var manifestEntry = archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.Name, "manifest.json", StringComparison.OrdinalIgnoreCase));
                if (manifestEntry is null)
                    return BadRequest(new { message = "模块包内缺少 manifest.json" });

                await using (var entryStream = manifestEntry.Open())
                {
                    manifest = await JsonSerializer.DeserializeAsync<ModuleManifest>(entryStream, ManifestJsonOptions, ct);
                }

                if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Version))
                    return BadRequest(new { message = "manifest.json 缺少有效的 id 或 version" });
                if (string.IsNullOrWhiteSpace(manifest.EntryAssembly) || string.IsNullOrWhiteSpace(manifest.EntryType))
                    return BadRequest(new { message = "manifest.json 缺少 entryAssembly 或 entryType" });
                if (manifest.ContractVersion != PlatformContract.CurrentVersion)
                    return BadRequest(new { message = $"契约版本不兼容：模块为 {manifest.ContractVersion}，平台要求 {PlatformContract.CurrentVersion}" });

                // 防路径穿越校验（id/version 禁止含路径分隔符）
                if (manifest.Id.Contains("..") || manifest.Id.Contains('/') || manifest.Id.Contains('\\') ||
                    manifest.Version.Contains("..") || manifest.Version.Contains('/') || manifest.Version.Contains('\\'))
                    return BadRequest(new { message = "manifest.json 中的 id 或 version 包含非法路径字符" });

                var targetDir = Path.GetFullPath(Path.Combine(_runtime.Catalog.RootDirectory, manifest.Id, manifest.Version));
                var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_runtime.Catalog.RootDirectory)) + Path.DirectorySeparatorChar;
                if (!targetDir.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    return BadRequest(new { message = "目标路径越界" });

                // 定位 manifest.json 所在前缀目录（支持包内直接平铺或套一层目录）
                var prefix = manifestEntry.FullName.Length > manifestEntry.Name.Length
                    ? manifestEntry.FullName[..^manifestEntry.Name.Length]
                    : "";

                Directory.CreateDirectory(targetDir);
                var targetDirWithSep = Path.TrimEndingDirectorySeparator(targetDir) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue; // 目录条目

                    var relative = !string.IsNullOrEmpty(prefix) && entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        ? entry.FullName[prefix.Length..]
                        : entry.FullName;

                    var destPath = Path.GetFullPath(Path.Combine(targetDir, relative));
                    if (!destPath.StartsWith(targetDirWithSep, StringComparison.OrdinalIgnoreCase))
                        return BadRequest(new { message = $"检测到非法压缩包路径（路径穿越）：{entry.FullName}" });

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }

            _runtime.Catalog.Rescan();
            if (_clusterSync is { IsClusterEnabled: true })
            {
                ms.Position = 0;
                await _clusterSync.PublishUploadAsync(manifest.Id, manifest.Version, ms, ct);
            }
            _audit.Record("Upload", manifest.Id, manifest.Version, CurrentActor, true, $"上传包 {package.FileName}");
            return Ok(new
            {
                id = manifest.Id,
                version = manifest.Version,
                displayName = manifest.DisplayName,
                clusterSynced = _clusterSync?.IsClusterEnabled ?? false,
                message = _clusterSync is { IsClusterEnabled: true }
                    ? $"模块 {manifest.DisplayName} ({manifest.Id}@{manifest.Version}) 上传成功，已广播同步至全集群节点"
                    : $"模块 {manifest.DisplayName} ({manifest.Id}@{manifest.Version}) 上传成功"
            });
        }
        catch (InvalidDataException)
        {
            return BadRequest(new { message = "压缩包已损坏或不是有效的 ZIP 文件" });
        }
        catch (Exception ex)
        {
            _audit.Record("Upload", package.FileName, "-", CurrentActor, false, ex.Message);
            return Problem(title: "模块包上传失败", detail: ex.Message);
        }
    }

    /// <summary>最近模块生命周期操作审计日志。</summary>
    [HttpGet("audit")]
    [RequirePermission("Modules.Manage")]
    public IActionResult Audit([FromQuery] int take = 100) => Ok(_audit.Recent(take));

    /// <summary>读取指定模块的声明式配置项及当前值。</summary>
    [HttpGet("{id}/settings")]
    [RequirePermission("Modules.Manage")]
    public IActionResult GetSettings(string id)
    {
        var descriptor = _runtime.Catalog.Find(id);
        if (descriptor is null)
            return NotFound(new { message = $"模块 {id} 未发现" });

        var loaded = _runtime.Loaded.TryGetValue(descriptor.Manifest.Id, out var loadedModule);
        var configRoute = loaded && loadedModule?.Instance is IConfigurable configurable
            ? configurable.ConfigurationRoute
            : null;

        var items = descriptor.Manifest.Settings.Select(s => new
        {
            key = s.Key,
            label = string.IsNullOrWhiteSpace(s.Label) ? s.Key : s.Label,
            description = s.Description,
            type = string.IsNullOrWhiteSpace(s.Type) ? "string" : s.Type.ToLowerInvariant(),
            defaultValue = s.DefaultValue,
            options = s.Options,
            group = s.Group,
            value = _settings.GetString(s.Key) ?? s.DefaultValue
        }).ToArray();

        return Ok(new
        {
            moduleId = descriptor.Manifest.Id,
            displayName = descriptor.Manifest.DisplayName,
            configurationRoute = configRoute,
            settings = items
        });
    }

    public sealed record SaveModuleSettingsRequest(Dictionary<string, string> Values);

    /// <summary>保存指定模块的声明式配置项（仅允许修改该模块 manifest.settings 中声明的键）。</summary>
    [HttpPut("{id}/settings")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> SaveSettings(string id, [FromBody] SaveModuleSettingsRequest request, CancellationToken ct)
    {
        var descriptor = _runtime.Catalog.Find(id);
        if (descriptor is null)
            return NotFound(new { message = $"模块 {id} 未发现" });
        if (descriptor.Manifest.Settings.Length == 0)
            return BadRequest(new { message = $"模块 {id} 未声明可配置项" });

        var allowed = descriptor.Manifest.Settings
            .Where(s => !string.IsNullOrWhiteSpace(s.Key))
            .ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

        var updated = 0;
        if (request?.Values is not null)
        {
            foreach (var (key, value) in request.Values)
            {
                if (!allowed.TryGetValue(key, out var schema))
                    continue;
                await _settings.SetStringAsync(schema.Key, value ?? "", ct);
                updated++;
            }
        }

        _audit.Record("Configure", descriptor.Manifest.Id, descriptor.Manifest.Version, CurrentActor, true, $"更新模块配置（{updated} 项）");
        return Ok(new { ok = true, updated, message = $"已保存「{descriptor.Manifest.DisplayName}」配置（{updated} 项）" });
    }

    /// <summary>将指定模块的声明式配置项重置为默认值。</summary>
    [HttpPost("{id}/settings/reset")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> ResetSettings(string id, CancellationToken ct)
    {
        var descriptor = _runtime.Catalog.Find(id);
        if (descriptor is null)
            return NotFound(new { message = $"模块 {id} 未发现" });
        if (descriptor.Manifest.Settings.Length == 0)
            return BadRequest(new { message = $"模块 {id} 未声明可配置项" });

        foreach (var s in descriptor.Manifest.Settings)
        {
            if (!string.IsNullOrWhiteSpace(s.Key))
                await _settings.SetStringAsync(s.Key, s.DefaultValue ?? "", ct);
        }

        _audit.Record("ResetConfig", descriptor.Manifest.Id, descriptor.Manifest.Version, CurrentActor, true, $"重置为默认配置（{descriptor.Manifest.Settings.Length} 项）");
        return Ok(new { ok = true, message = $"已将「{descriptor.Manifest.DisplayName}」恢复为默认配置" });
    }

    /// <summary>动态加载模块（不重启宿主，控制器端点即时上线）。</summary>
    [HttpPost("{id}/load")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> Load(string id, CancellationToken ct)
    {
        var descriptor = _runtime.Catalog.Find(id);
        if (descriptor is null)
            return NotFound(new { message = $"模块 {id} 未发现" });

        try
        {
            var loaded = _runtime.Load(descriptor, null, _partManager);
            await _runtime.StartAsync(loaded, ct);
            if (_clusterSync is { IsClusterEnabled: true })
                await _clusterSync.PublishLifecycleAsync(ClusterModuleSyncAction.Load, id, descriptor.Manifest.Version, ct);
            _audit.Record("Load", id, descriptor.Manifest.Version, CurrentActor, true, "动态加载并启动");
            return Ok(new { id, state = descriptor.State.ToString(), message = $"模块 {id} 已加载" });
        }
        catch (InvalidOperationException ex)
        {
            _audit.Record("Load", id, descriptor.Manifest.Version, CurrentActor, false, ex.Message);
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _audit.Record("Load", id, descriptor.Manifest.Version, CurrentActor, false, ex.Message);
            return Problem(title: "模块加载失败", detail: ex.Message);
        }
    }

    /// <summary>动态卸载模块（五段停机 + 软卸载停靠区，端点即时下线，并清理该模块声明的配置项）。</summary>
    [HttpPost("{id}/unload")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> Unload(string id, CancellationToken ct)
    {
        var descriptor = _runtime.Catalog.Find(id);
        var version = descriptor?.Manifest.Version ?? "-";
        try
        {
            var ok = await _runtime.UnloadAsync(id, _partManager, ct);
            var cleared = 0;
            if (ok && descriptor is not null && descriptor.Manifest.Settings.Length > 0)
            {
                foreach (var s in descriptor.Manifest.Settings)
                {
                    if (!string.IsNullOrWhiteSpace(s.Key))
                    {
                        await _settings.DeleteAsync(s.Key, ct);
                        cleared++;
                    }
                }
            }
            if (ok && _clusterSync is { IsClusterEnabled: true })
                await _clusterSync.PublishLifecycleAsync(ClusterModuleSyncAction.Unload, id, version, ct);
            var detail = ok
                ? (cleared > 0 ? $"动态卸载完成（已重置 {cleared} 项模块配置）" : "动态卸载完成")
                : "模块未处于加载状态";
            _audit.Record("Unload", id, version, CurrentActor, ok, detail);
            return ok
                ? Ok(new { id, state = _runtime.Catalog.Find(id)?.State.ToString(), message = cleared > 0 ? $"模块 {id} 已卸载，并已重置其配置" : $"模块 {id} 已卸载" })
                : NotFound(new { message = $"模块 {id} 未处于加载状态" });
        }
        catch (InvalidOperationException ex)
        {
            _audit.Record("Unload", id, version, CurrentActor, false, ex.Message);
            return Conflict(new { message = ex.Message });
        }
    }

    /// <summary>导出已安装模块为标准 .zip 包（可直接用于分发或在模块中心上传热安装）。</summary>
    [HttpGet("{id}/export")]
    [RequirePermission("Modules.Manage")]
    public IActionResult ExportInstalled(string id)
    {
        var descriptor = _runtime.Catalog.Find(id);
        if (descriptor is null || !Directory.Exists(descriptor.Directory))
            return NotFound(new { message = $"模块 {id} 未安装或目录不存在" });

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var rootFull = Path.GetFullPath(descriptor.Directory);
            foreach (var file in Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(rootFull, file).Replace('\\', '/');
                zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
            }
        }

        _audit.Record("Export", id, descriptor.Manifest.Version, CurrentActor, true, "导出已安装模块 .zip 包");
        var fileName = $"{descriptor.Manifest.Id}-{descriptor.Manifest.Version}.zip";
        return File(ms.ToArray(), "application/zip", fileName);
    }

    /// <summary>扫描本地源码仓库 src/Modules 下的可打包模块列表（供开发者一键编译打包/安装）。</summary>
    [HttpGet("dev/sources")]
    [RequirePermission("Modules.Manage")]
    public IActionResult ListDevSources()
    {
        if (!_env.IsDevelopment())
            return NotFound(ApiResult.Fail("仅开发环境支持源码模块扫描", 404));

        var srcModulesDir = ResolveSourceModulesRoot();
        if (srcModulesDir is null)
            return Ok(new { available = false, sources = Array.Empty<object>() });

        var list = DiscoverSourceModules(srcModulesDir)
            .OrderBy(s => s.Manifest.DisplayOrder)
            .ThenBy(s => s.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .Select(s => new
            {
                id = s.Manifest.Id,
                displayName = s.Manifest.DisplayName,
                version = s.Manifest.Version,
                description = s.Manifest.Description,
                entryAssembly = s.Manifest.EntryAssembly,
                frontendAssembly = s.Manifest.FrontendAssembly,
                hasFrontend = !string.IsNullOrWhiteSpace(s.FrontendProjectPath),
                installed = _runtime.Catalog.Find(s.Manifest.Id) is not null
            })
            .ToArray();

        return Ok(new { available = true, sources = list });
    }

    public sealed record DevPackRequest(string Id, string? Configuration = "Debug", bool Install = false);

    /// <summary>开发者一键编译并打包源码模块：可下载标准 .zip 包，或直接安装到 modules/installed 并触发重扫。</summary>
    [HttpPost("dev/pack")]
    [RequirePermission("Modules.Manage")]
    public async Task<IActionResult> DevPack([FromBody] DevPackRequest request, CancellationToken ct)
    {
        if (!_env.IsDevelopment())
            return NotFound(ApiResult.Fail("仅开发环境支持源码模块编译打包", 404));

        if (string.IsNullOrWhiteSpace(request.Id))
            return BadRequest(new { message = "请指定要打包的模块 ID" });

        var srcModulesDir = ResolveSourceModulesRoot();
        if (srcModulesDir is null)
            return BadRequest(new { message = "当前运行环境未找到 src/Modules 源码目录（仅开发环境支持源码打包）" });

        var source = DiscoverSourceModules(srcModulesDir)
            .FirstOrDefault(s => string.Equals(s.Manifest.Id, request.Id.Trim(), StringComparison.OrdinalIgnoreCase));
        if (source is null)
            return NotFound(new { message = $"源码目录中未找到模块 {request.Id}" });

        var config = string.Equals(request.Configuration, "Release", StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";

        var staging = Path.Combine(Path.GetTempPath(), $"sf-pack-{source.Manifest.Id}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            // 1. 编译后端项目（开启 CopyLocalLockFileAssemblies 以输出 Domain/Application/Infrastructure 及模块自有依赖）
            var (okBack, errBack) = await RunDotnetBuildAsync(source.BackendProjectPath, config, copyLocalLockFileAssemblies: true, ct);
            if (!okBack)
            {
                _audit.Record("DevPack", source.Manifest.Id, source.Manifest.Version, CurrentActor, false, $"后端编译失败：{errBack}");
                return BadRequest(new { message = $"后端项目编译失败：{errBack}" });
            }

            // 2. 编译前端 RCL 项目（若存在）
            if (!string.IsNullOrWhiteSpace(source.FrontendProjectPath))
            {
                var (okFront, errFront) = await RunDotnetBuildAsync(source.FrontendProjectPath, config, copyLocalLockFileAssemblies: false, ct);
                if (!okFront)
                {
                    _audit.Record("DevPack", source.Manifest.Id, source.Manifest.Version, CurrentActor, false, $"前端编译失败：{errFront}");
                    return BadRequest(new { message = $"前端项目编译失败：{errFront}" });
                }
            }

            // 3. 归集标准模块包结构（与 scripts/build-module.ps1 对齐）：manifest.json + 后端主/子层 DLL + 前端 Web RCL DLL + localization/ + assets/
            System.IO.File.Copy(source.ManifestPath, Path.Combine(staging, "manifest.json"), overwrite: true);

            var backendBin = Path.Combine(Path.GetDirectoryName(source.BackendProjectPath)!, "bin", config, "net10.0");
            var entryDll = source.Manifest.EntryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? source.Manifest.EntryAssembly
                : source.Manifest.EntryAssembly + ".dll";
            var entryDllPath = Path.Combine(backendBin, entryDll);
            if (!System.IO.File.Exists(entryDllPath))
                return BadRequest(new { message = $"编译产物中未找到入口程序集：{entryDll}" });

            foreach (var file in Directory.EnumerateFiles(backendBin))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    continue;

                var baseName = Path.GetFileNameWithoutExtension(file);
                if (IsHostSharedAssembly(baseName))
                    continue;

                System.IO.File.Copy(file, Path.Combine(staging, Path.GetFileName(file)), overwrite: true);
            }

            if (!string.IsNullOrWhiteSpace(source.FrontendProjectPath))
            {
                var frontendDir = Path.GetDirectoryName(source.FrontendProjectPath)!;
                var frontendBin = Path.Combine(frontendDir, "bin", config, "net10.0");
                if (Directory.Exists(frontendBin))
                {
                    foreach (var file in Directory.EnumerateFiles(frontendBin, "*.dll"))
                    {
                        var baseName = Path.GetFileNameWithoutExtension(file);
                        if (IsHostSharedAssembly(baseName))
                            continue;
                        System.IO.File.Copy(file, Path.Combine(staging, Path.GetFileName(file)), overwrite: true);
                    }
                }

                // 模块前端静态资源（{Module}.Web/assets/**）
                CopyDirectoryIfExists(Path.Combine(frontendDir, "assets"), Path.Combine(staging, "assets"));
            }

            var moduleDir = Path.GetDirectoryName(source.ManifestPath)!;
            CopyDirectoryIfExists(Path.Combine(moduleDir, "localization"), Path.Combine(staging, "localization"));
            CopyDirectoryIfExists(Path.Combine(moduleDir, "assets"), Path.Combine(staging, "assets"));

            if (request.Install)
            {
                var targetDir = Path.Combine(_runtime.Catalog.RootDirectory, source.Manifest.Id, source.Manifest.Version);
                CopyDirectoryIfExists(staging, targetDir);
                _runtime.Catalog.Rescan();
                _audit.Record("DevPack", source.Manifest.Id, source.Manifest.Version, CurrentActor, true, $"源码编译（{config}）并安装至本地");
                return Ok(new
                {
                    ok = true,
                    id = source.Manifest.Id,
                    version = source.Manifest.Version,
                    message = $"模块 {source.Manifest.DisplayName}（v{source.Manifest.Version}）已编译并安装，可直接点击加载或热更新"
                });
            }

            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(staging, file).Replace('\\', '/');
                    zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                }
            }

            _audit.Record("DevPack", source.Manifest.Id, source.Manifest.Version, CurrentActor, true, $"源码编译（{config}）并导出 .zip");
            return File(ms.ToArray(), "application/zip", $"{source.Manifest.Id}-{source.Manifest.Version}.zip");
        }
        catch (IOException ex)
        {
            _audit.Record("DevPack", source.Manifest.Id, source.Manifest.Version, CurrentActor, false, $"文件占用：{ex.Message}");
            return Conflict(new { message = $"写入模块目录失败（文件正被占用，请先卸载该模块或重启宿主后再试）：{ex.Message}" });
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private sealed record SourceModuleInfo(
        ModuleManifest Manifest,
        string ManifestPath,
        string BackendProjectPath,
        string? FrontendProjectPath);

    private string? ResolveSourceModulesRoot()
    {
        var dir = new DirectoryInfo(Path.GetFullPath(_runtime.Catalog.RootDirectory));
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Modules");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    private static List<SourceModuleInfo> DiscoverSourceModules(string srcModulesDir)
    {
        var result = new List<SourceModuleInfo>();
        foreach (var manifestPath in Directory.EnumerateFiles(srcModulesDir, "manifest.json", SearchOption.AllDirectories))
        {
            if (manifestPath.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                manifestPath.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var manifest = JsonSerializer.Deserialize<ModuleManifest>(System.IO.File.ReadAllText(manifestPath), ManifestJsonOptions);
                if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
                    continue;

                var projDir = Path.GetDirectoryName(manifestPath)!;
                var backendCsproj = Directory.EnumerateFiles(projDir, "*.csproj").FirstOrDefault();
                if (backendCsproj is null)
                    continue;

                string? frontendCsproj = null;
                if (!string.IsNullOrWhiteSpace(manifest.FrontendAssembly))
                {
                    var parentDir = Directory.GetParent(projDir)?.FullName;
                    if (parentDir is not null)
                    {
                        var frontDir = Path.Combine(parentDir, manifest.FrontendAssembly);
                        if (Directory.Exists(frontDir))
                            frontendCsproj = Directory.EnumerateFiles(frontDir, "*.csproj").FirstOrDefault();
                    }
                }

                result.Add(new SourceModuleInfo(manifest, manifestPath, backendCsproj, frontendCsproj));
            }
            catch { /* 跳过无效 manifest */ }
        }
        return result;
    }

    private static readonly string[] HostSharedPrefixes =
    [
        "BlazorBoilerplate.", "System.", "Microsoft.", "netstandard", "mscorlib",
        "Npgsql", "MySql", "SQLite", "e_sqlite3", "Azure.", "BouncyCastle",
        "Google.", "K4os.", "ZstdSharp", "Mono.", "Humanizer", "AntDesign",
        "OneOf", "Newtonsoft"
    ];

    private static bool IsHostSharedAssembly(string baseName) =>
        HostSharedPrefixes.Any(p => baseName.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static async Task<(bool Ok, string Error)> RunDotnetBuildAsync(
        string csprojPath, string configuration, bool copyLocalLockFileAssemblies, CancellationToken ct)
    {
        var copyLocalArg = copyLocalLockFileAssemblies ? " -p:CopyLocalLockFileAssemblies=true" : "";
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"build \"{csprojPath}\" -c {configuration}{copyLocalArg} --no-restore",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc is null)
            return (false, "无法启动 dotnet 进程");

        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode == 0)
            return (true, "");

        var errLine = (stderr + "\n" + stdout)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => l.Contains(": error ", StringComparison.OrdinalIgnoreCase))
            ?? $"exit code {proc.ExitCode}";
        return (false, errLine.Trim());
    }

    private static void CopyDirectoryIfExists(string sourceDir, string targetDir)
    {
        if (!Directory.Exists(sourceDir))
            return;
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            System.IO.File.Copy(file, dest, overwrite: true);
        }
    }
}
