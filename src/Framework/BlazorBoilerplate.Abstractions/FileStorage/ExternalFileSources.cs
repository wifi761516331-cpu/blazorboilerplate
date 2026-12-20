namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>
/// 平台保留的文件来源标识：这类来源写入对象存储后不会被文件管理模块登记为用户可见文件，
/// 仅作为基础设施内部存储（如集群模块热同步的模块包）。
/// </summary>
public static class ExternalFileSources
{
    /// <summary>集群模块热同步使用的模块 .zip 包。</summary>
    public const string ClusterModules = "cluster-modules";

    /// <summary>是否为基础设施内部保留来源（文件管理模块应忽略其登记事件）。</summary>
    public static bool IsInternal(string? sourceModule) =>
        string.Equals(sourceModule, ClusterModules, StringComparison.OrdinalIgnoreCase);
}
