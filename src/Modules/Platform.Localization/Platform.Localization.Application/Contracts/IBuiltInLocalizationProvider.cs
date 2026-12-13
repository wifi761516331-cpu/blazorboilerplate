namespace Platform.Localization.Application;

/// <summary>
/// 内置与模块磁盘多语言词典提供者抽象：
/// 隔离宿主文件系统（<c>modules/installed/{id}/{ver}/localization/*.json</c>）与核心默认词典读取，
/// 使 Application 层零依赖 <c>IHostEnvironment</c> 与 Infrastructure 实现。
/// </summary>
public interface IBuiltInLocalizationProvider
{
    /// <summary>宿主核心（core）内置默认词条列表。</summary>
    IReadOnlyList<BuiltInResourceSeed> CoreEntries { get; }

    /// <summary>按文化选取核心种子词条的默认译文。</summary>
    string GetValueForSeed(BuiltInResourceSeed seed, string culture);

    /// <summary>尝试查找某文化某键的内置默认值（先查核心内置词典，再查各模块磁盘 localization/{culture}.json）。</summary>
    string? TryGetDefaultValue(string culture, string key);

    /// <summary>扫描所有已安装模块磁盘中的 <c>localization/*.json</c> 词典文件。</summary>
    Task<IReadOnlyList<(string ModuleId, string Culture, Dictionary<string, string> Entries)>> ReadModuleBundlesAsync(
        CancellationToken ct = default);
}
