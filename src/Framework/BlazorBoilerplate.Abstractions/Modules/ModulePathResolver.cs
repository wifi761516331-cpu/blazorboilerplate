namespace BlazorBoilerplate.Abstractions.Modules;

/// <summary>
/// 模块安装根目录解析器：统一「API 模块运行时 / 前端加载器 / 模块本地化词典」三处的路径口径。
/// 规则：
/// - 未配置 → 默认 <c>modules/installed</c>；
/// - 绝对路径 → 直接采用（容器部署用此形态，路径不再依赖源码树目录深度）；
/// - 相对路径 → 自候选基准目录逐级向上查找同名目录，最多 6 级，兼容 <c>src/Hosts/Xxx</c> 这类嵌套布局。
/// </summary>
public static class ModulePathResolver
{
    /// <summary>默认模块安装根目录（相对仓库根或工作目录）。</summary>
    public const string DefaultPackagesRoot = "modules/installed";

    /// <summary>相对路径向上查找的最大层级。</summary>
    private const int MaxSearchDepth = 6;

    /// <summary>
    /// 解析模块安装根目录。
    /// </summary>
    /// <param name="configuredRoot">配置值（<c>ModuleRuntime:PackagesRoot</c>），可为空。</param>
    /// <param name="searchBases">相对路径查找的候选基准目录，按优先级排列（内容根、工作目录等）。</param>
    public static string Resolve(string? configuredRoot, params string?[] searchBases)
    {
        var root = string.IsNullOrWhiteSpace(configuredRoot)
            ? DefaultPackagesRoot
            : configuredRoot.Trim();

        // 绝对路径：直接采用（容器部署把模块挂到独立目录时的标准写法）
        if (Path.IsPathRooted(root))
            return Path.GetFullPath(root);

        foreach (var baseDir in searchBases)
        {
            if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir))
                continue;

            var found = SearchUpwards(baseDir, root);
            if (found is not null)
                return found;
        }

        // 全部候选未命中：以工作目录为基准返回（目录可能尚未生成，调用方负责判空）
        var cwd = Directory.GetCurrentDirectory();
        return SearchUpwards(cwd, root) ?? Path.GetFullPath(Path.Combine(cwd, root));
    }

    private static string? SearchUpwards(string startDir, string relativeRoot)
    {
        var dir = new DirectoryInfo(startDir);
        for (var i = 0; i < MaxSearchDepth && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, relativeRoot);
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);

            dir = dir.Parent;
        }

        return null;
    }
}
