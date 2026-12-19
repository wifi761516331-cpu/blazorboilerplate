using Microsoft.Extensions.Configuration;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台数据目录解析器：统一「SQLite 数据库 / setup.json / auth.key / 本地文件存储」的落盘根目录口径。
/// 配置键：<c>BlazorBoilerplate:DataDirectory</c>（可用环境变量 <c>BlazorBoilerplate__DataDirectory</c> 覆盖）。
/// 规则：
/// - 配置为绝对路径 → 直接采用（容器部署把数据挂到独立卷时使用）；
/// - 未配置或为相对路径 → 相对宿主内容根目录的 <c>data</c> 子目录，保证与模块落盘位置一致。
/// </summary>
public static class PlatformDataDirectory
{
    /// <summary>配置键（.NET 环境变量映射为 <c>BlazorBoilerplate__DataDirectory</c>）。</summary>
    public const string ConfigKey = "BlazorBoilerplate:DataDirectory";

    /// <summary>按配置解析数据目录；未配置时回退到 <paramref name="contentRootPath"/>/data。</summary>
    public static string Resolve(IConfiguration configuration, string contentRootPath)
    {
        var configured = configuration?[ConfigKey];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        return Path.IsPathRooted(contentRootPath)
            ? Path.Combine(contentRootPath, "data")
            : Path.Combine(Directory.GetCurrentDirectory(), "data");
    }
}
