namespace BlazorBoilerplate.Abstractions;

/// <summary>前端可见的语言选项（Server / WASM 共用）。</summary>
public sealed record LanguageOption(
    Guid Id,
    string Culture,
    string Name,
    string DisplayName,
    string UniqueSeoCode,
    string FlagCode,
    bool Rtl,
    bool IsDefault,
    bool Published,
    int DisplayOrder);

/// <summary>
/// 跨端多语言服务契约（宿主与所有模块前端 RCL 共用，支持 @inject ILocalizationService L）：
/// 索引器 L["key"] 按当前文化实时返回译文；未命中时返回默认兜底文本或原始 key。
/// </summary>
public interface ILocalizationService
{
    string CurrentCulture { get; }
    bool IsRtl { get; }
    TimeZoneInfo TimeZone { get; }
    IReadOnlyList<LanguageOption> Languages { get; }

    /// <summary>按 key 取译文（未命中返回 key）。</summary>
    string this[string key] { get; }

    /// <summary>按 key 取译文，未命中时返回指定的默认文案（确保模块未加载或词条缺失时页面不裸露 key）。</summary>
    string T(string key, string fallback);

    /// <summary>按 key 取格式化译文。</summary>
    string Format(string key, string fallback, params object[] args);

    /// <summary>将后端 UTC 时间（含 SQLite 读出的 Unspecified）转换为当前用户所在地区本地时间。</summary>
    DateTime ToLocalTime(DateTime utc);

    /// <summary>格式化 UTC 时间为当前用户所在地区与语言文化的本地时间字符串（默认 "g" 按地区自动切换格式）。</summary>
    string FormatTime(DateTime utc, string format = "g");

    /// <summary>格式化可空 UTC 时间为当前用户所在地区与语言文化的本地时间字符串。</summary>
    string FormatTime(DateTime? utc, string format = "g", string empty = "—");

    /// <summary>格式化 DateTimeOffset 为当前用户所在地区与语言文化的本地时间字符串。</summary>
    string FormatTime(DateTimeOffset utc, string format = "g");

    /// <summary>语言或词典变更事件（页面/布局订阅后触发局部重渲染）。</summary>
    event Action? Changed;

    Task InitializeAsync(CancellationToken ct = default);
    Task LoadLanguagesAsync(CancellationToken ct = default);
    Task SetCultureAsync(string culture, bool persist = true, CancellationToken ct = default);
    Task RefreshBundleAsync(CancellationToken ct = default);
}

