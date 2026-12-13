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
}
