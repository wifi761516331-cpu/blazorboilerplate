namespace BlazorBoilerplate.ModuleRuntime;

/// <summary>模块运行时选项（来自 appsettings 的 "ModuleRuntime" 节）。</summary>
public sealed class ModuleRuntimeOptions
{
    public const string SectionName = "ModuleRuntime";

    /// <summary>模块包根目录。相对路径时从当前目录向上查找。</summary>
    public string PackagesRoot { get; set; } = "modules/installed";

    /// <summary>启动时自动按序加载全部已安装模块（nopCommerce 风格）。</summary>
    public bool AutoLoadOnStartup { get; set; } = true;

    /// <summary>动态卸载时排空等待秒数。</summary>
    public int DrainTimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// 仅加载指定模块白名单（留空表示加载全部）。
    /// 用于微服务拆分：同一镜像配置 IncludeModules=["files"] 即可作为独立文件微服务运行。
    /// </summary>
    public string[] IncludeModules { get; set; } = [];

    /// <summary>
    /// 排除加载的模块黑名单（已拆分为独立微服务的模块可在主宿主中排除）。
    /// </summary>
    public string[] ExcludeModules { get; set; } = [];
}
