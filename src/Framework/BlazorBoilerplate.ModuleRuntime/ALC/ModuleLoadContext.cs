using System.Reflection;
using System.Runtime.Loader;

namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>
/// 每个模块一个独立、可回收的 AssemblyLoadContext（解析顺序对齐 blazorboilerplate 实战方案）：
///   1) 平台契约程序集白名单（Abstractions / ModuleRuntime / Cqrs / Persistence）→ 默认 ALC（必须类型单一）；
///   2) 宿主/共享框架已有、且版本不低于模块引用版本的程序集 → 默认 ALC（避免第二份类型身份）；
///   3) 其余模块包自带私有依赖（deps.json 解析 + 同目录平铺探测兜底）→ 模块 ALC 内存流加载（不锁磁盘文件）；
///   4) 包里也没有的框架程序集（System.* / Microsoft.*）→ 默认 ALC。
/// 关键：平台共享契约必须回落默认上下文，否则 Host 与模块拿到两个类型身份的 IModule / Manifest。
/// </summary>
public sealed class ModuleLoadContext : AssemblyLoadContext
{
    /// <summary>必须回落默认上下文的共享程序集白名单。</summary>
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.Ordinal)
    {
        "BlazorBoilerplate.Abstractions",
        "BlazorBoilerplate.ModuleRuntime",
        "BlazorBoilerplate.Core",          // 自研 CQRS 内核：Handler 接口必须与宿主 Dispatcher 同一类型身份
        "BlazorBoilerplate.Persistence"    // 平台持久化：PlatformDbContext / ISettingsService 由宿主提供
    };

    /// <summary>
    /// 宿主默认 ALC 可解析到的程序集版本（共享框架 + 宿主静态依赖）。
    /// 宿主版本 ≥ 模块引用版本 → 回落默认 ALC；模块版本更高 → 允许模块 ALC 加载私有副本
    /// （不能按 System./Microsoft. 前缀一刀切，否则模块升级版依赖被错误绑定到宿主旧版本）。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Version> DefaultAssemblyVersions = BuildDefaultAssemblyVersions();

    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _moduleDirectory;

    /// <param name="moduleDirectory">模块包目录（含 manifest.json）。</param>
    /// <param name="entryAssemblyPath">入口程序集完整路径 —— AssemblyDependencyResolver 依据它定位同名 deps.json 解析私有依赖（必须传程序集路径而非目录，否则解析恒为 null）。</param>
    public ModuleLoadContext(string moduleDirectory, string entryAssemblyPath)
        : base($"PlatformModule::{Path.GetFileName(moduleDirectory)}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
        _moduleDirectory = Path.GetDirectoryName(Path.GetFullPath(entryAssemblyPath))!;
    }

    private static IReadOnlyDictionary<string, Version> BuildDefaultAssemblyVersions()
    {
        var result = new Dictionary<string, Version>(StringComparer.Ordinal);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string tpa)
            return result;

        foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var name = AssemblyName.GetAssemblyName(path);
                if (string.IsNullOrEmpty(name.Name))
                    continue;
                var version = name.Version ?? new Version(0, 0, 0, 0);
                if (!result.TryGetValue(name.Name, out var existing) || version > existing)
                    result[name.Name] = version;
            }
            catch (BadImageFormatException)
            {
                // 原生 DLL / 非托管资源，跳过
            }
            catch (FileNotFoundException)
            {
                // TPA 中已不存在的条目，跳过
            }
        }
        return result;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.IsNullOrEmpty(name))
            return null;

        // 1) 平台契约 → 默认 ALC，保证 IModule / Manifest 类型身份单一（简单名绑定，忽略打包盖章的版本号）
        if (SharedAssemblies.Contains(name) || name is "System" or "netstandard" or "mscorlib")
            return Assembly.Load(new AssemblyName(name));

        // 2) 宿主已有同版本或更高版本 → 默认 ALC（类型身份必须一致）
        if (assemblyName.Version is not null &&
            DefaultAssemblyVersions.TryGetValue(name, out var hostVersion) &&
            hostVersion >= assemblyName.Version)
        {
            try
            {
                return Assembly.Load(new AssemblyName(name));
            }
            catch (FileNotFoundException)
            {
                // TPA 声明但当前无法加载，继续按包内依赖解析
            }
            catch (FileLoadException)
            {
                // 同上，可恢复的加载问题不升级为模块加载失败
            }
        }

        // 3) 模块私有依赖：deps.json 解析 + 同目录平铺探测兜底（deps.json 缺失/过期时不误落默认 ALC）
        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            var localPath = Path.Combine(_moduleDirectory, name + ".dll");
            if (File.Exists(localPath))
                path = localPath;
        }
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            return LoadAssemblyNoLock(path);

        // 4) 包里没有的框架程序集 → 默认 ALC
        if (name.StartsWith("System.", StringComparison.Ordinal) ||
            name.StartsWith("Microsoft.", StringComparison.Ordinal) ||
            name.StartsWith("netstandard", StringComparison.Ordinal))
            return Assembly.Load(new AssemblyName(name));

        return null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is not null ? LoadUnmanagedDllFromPath(path) : nint.Zero;
    }

    /// <summary>
    /// 从内存流加载程序集（含可选 .pdb），避免操作系统对磁盘 DLL 持有句柄锁，
    /// 模块卸载 / 换版本后可立即覆盖或删除磁盘文件（blazorboilerplate 同款方案）。
    /// </summary>
    public Assembly LoadAssemblyNoLock(string assemblyPath)
    {
        using var dllStream = new MemoryStream(File.ReadAllBytes(assemblyPath));
        var pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        if (File.Exists(pdbPath))
        {
            using var pdbStream = new MemoryStream(File.ReadAllBytes(pdbPath));
            return LoadFromStream(dllStream, pdbStream);
        }
        return LoadFromStream(dllStream);
    }
}
