using System.Reflection;
using System.Runtime.Loader;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// 模块前端加载器：扫描 modules/installed/{id}/{version}/，读取 manifest 的
/// frontendAssembly 字段并加载对应 RCL，注册进 <see cref="ModuleFrontendRegistry"/>。
/// 启动期 LoadAll 全量加载；运行期 LoadOne/UnloadOne 与 API 宿主的模块装卸同步
/// （Modules 管理页操作成功后调用），Router 经 Registry.Version @key 整体重建路由表，页面即时上下线。
/// </summary>
public sealed class ModuleFrontendLoader(
    string modulesRoot,
    ModuleFrontendRegistry registry,
    UiSlotRegistry slotRegistry,
    DynamicPagePermissions pagePermissions,
    ILogger<ModuleFrontendLoader> logger)
{
    /// <summary>模块安装根目录（modules/installed）。</summary>
    public string ModulesRoot { get; } = modulesRoot;

    /// <summary>加载 modulesRoot 下所有模块的前端程序集（启动期）。</summary>
    public void LoadAll(string modulesRoot)
    {
        if (!Directory.Exists(modulesRoot))
            return;

        foreach (var manifestPath in Directory.EnumerateFiles(modulesRoot, "manifest.json", SearchOption.AllDirectories))
        {
            try
            {
                var manifest = System.Text.Json.JsonSerializer.Deserialize<BlazorBoilerplate.Abstractions.ModuleManifest>(
                    File.ReadAllText(manifestPath));

                if (manifest is null || string.IsNullOrWhiteSpace(manifest.FrontendAssembly))
                    continue;

                LoadFrontendAssembly(manifest, Path.Combine(Path.GetDirectoryName(manifestPath)!,
                    manifest.FrontendAssembly + ".dll"));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "加载模块前端失败：{Manifest}", manifestPath);
            }
        }
    }

    /// <summary>
    /// 运行期加载单个模块前端（与 API 宿主 Load 成功后同步调用）。
    /// 找 modulesRoot 下 manifest.Id 匹配的模块目录，加载其 RCL 并注册页面权限与插槽。
    /// </summary>
    public bool LoadOne(string moduleId)
    {
        try
        {
            if (registry.FindByModule(moduleId) is not null)
                return true; // 已加载，幂等成功

            var manifestPath = FindManifest(moduleId, ModulesRoot);
            if (manifestPath is null)
            {
                logger.LogWarning("运行期加载前端失败：未找到模块 {Id} 的 manifest", moduleId);
                return false;
            }

            var manifest = System.Text.Json.JsonSerializer.Deserialize<BlazorBoilerplate.Abstractions.ModuleManifest>(
                File.ReadAllText(manifestPath));
            if (manifest is null || string.IsNullOrWhiteSpace(manifest.FrontendAssembly))
            {
                logger.LogInformation("模块 {Id} 无前端程序集声明，跳过前端加载", moduleId);
                registry.NotifyChanged();
                return true;
            }

            return LoadFrontendAssembly(manifest, Path.Combine(Path.GetDirectoryName(manifestPath)!,
                manifest.FrontendAssembly + ".dll"));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "运行期加载模块前端失败：{Id}", moduleId);
            return false;
        }
    }

    /// <summary>
    /// 运行期卸载单个模块前端（与 API 宿主 Unload 成功后同步调用）：
    /// 页面路由 / 插槽 / 页面权限同步下线。程序集不真正卸载（非 collectible），重载同版本将幂等复用。
    /// </summary>
    public bool UnloadOne(string moduleId)
    {
        try
        {
            var assemblyName = registry.FindByModule(moduleId)?.GetName().Name;
            if (assemblyName is not null)
            {
                // 先回收插槽与页面权限，再移除注册表触发 Changed，确保 Slot 组件重渲染时立即移除已卸载组件
                slotRegistry.RemoveAssembly(assemblyName);
                pagePermissions.RemoveAssembly(assemblyName);
                if (registry.RemoveByModule(moduleId))
                {
                    logger.LogInformation("模块前端已卸载 {Assembly}（{Id}）", assemblyName, moduleId);
                    return true;
                }
            }

            // 未注册也通知侧边栏刷新（无前端程序集的模块，或启动后从未加载过）
            registry.NotifyChanged();
            return registry.FindByModule(moduleId) is null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "运行期卸载模块前端失败：{Id}", moduleId);
            return false;
        }
    }

    /// <summary>加载单个前端程序集并注册：Router 路由 + 插槽 + 页面权限。返回是否成功。</summary>
    private bool LoadFrontendAssembly(BlazorBoilerplate.Abstractions.ModuleManifest manifest, string dllPath)
    {
        if (!File.Exists(dllPath))
        {
            logger.LogWarning("模块 {Id} 声明前端程序集 {Assembly} 但文件不存在",
                manifest.Id, manifest.FrontendAssembly);
            return false;
        }

        var expectedName = Path.GetFileNameWithoutExtension(dllPath);
        var assembly = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a =>
            string.Equals(a.GetName().Name, expectedName, StringComparison.OrdinalIgnoreCase));
        if (assembly is null)
        {
            // 内存流加载：避免 Windows 下 Assembly.LoadFrom 锁住 modules/installed/*.Web.dll，支持在线覆盖打包安装
            using var ms = new MemoryStream(File.ReadAllBytes(dllPath));
            assembly = AssemblyLoadContext.Default.LoadFromStream(ms);
        }
        // 先注册插槽与页面权限，再加入注册表触发 Changed，确保 Slot 组件重渲染时立即可见新组件
        slotRegistry.RegisterFromAssembly(assembly, manifest.Id);
        pagePermissions.AddRules(assembly.GetName().Name ?? manifest.FrontendAssembly ?? manifest.Id, GetPagePermissions(assembly));
        registry.Add(manifest.Id, assembly);
        logger.LogInformation("已加载模块前端 {Assembly}（{Id} v{Version}）",
            manifest.FrontendAssembly, manifest.Id, manifest.Version);
        return true;
    }

    /// <summary>在 modulesRoot 下按 manifest.Id 定位模块目录（{id}/{version}/manifest.json）。</summary>
    private static string? FindManifest(string moduleId, string modulesRoot)
    {
        if (!Directory.Exists(modulesRoot))
            return null;

        return Directory
            .EnumerateFiles(modulesRoot, "manifest.json", SearchOption.AllDirectories)
            .FirstOrDefault(path =>
            {
                try
                {
                    var manifest = System.Text.Json.JsonSerializer
                        .Deserialize<BlazorBoilerplate.Abstractions.ModuleManifest>(File.ReadAllText(path));
                    return string.Equals(manifest?.Id, moduleId, StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            });
    }

    /// <summary>扫描程序集中 IRouteProvider 声明的页面权限规则（GetTypes 防 ReflectionTypeLoadException）。</summary>
    private static IEnumerable<BlazorBoilerplate.Abstractions.PagePermissionRule> GetPagePermissions(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray(); }

        return types
            .Where(t => typeof(BlazorBoilerplate.Abstractions.IRouteProvider).IsAssignableFrom(t)
                        && t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => ((BlazorBoilerplate.Abstractions.IRouteProvider)Activator.CreateInstance(t)!).PagePermissions);
    }
}
