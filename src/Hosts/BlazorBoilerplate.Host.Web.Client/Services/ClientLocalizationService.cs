using System.Globalization;
using System.Net.Http.Json;
using AntDesign;
using Microsoft.JSInterop;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Host.Web.Client.Services;

/// <summary>
/// 双端（Server / WASM）多语言运行时服务实现：
/// - 拉取已启用语言列表与按回退链合并的词典包；
/// - 持久化当前语言到 localStorage，同步切换 AntDesign.LocaleProvider、CultureInfo 与 RTL 文档方向；
/// - 当多语言模块未加载时自动优雅降级为内置 zh-CN / en-US 与默认文案。
/// </summary>
public sealed class ClientLocalizationService(IHttpClientFactory httpClientFactory, IJSRuntime js) : ILocalizationService
{
    private const string StorageKey = "sf_culture";

    private static readonly LanguageOption[] FallbackLanguages =
    [
        new(Guid.Empty, "zh-CN", "Chinese (Simplified)", "简体中文", "zh", "CN", false, true, true, 1),
        new(Guid.Empty, "en-US", "English (United States)", "English", "en", "US", false, false, true, 2),
    ];

    private Dictionary<string, string> _bundle = new(StringComparer.OrdinalIgnoreCase);
    private LanguageOption[] _languages = FallbackLanguages;
    private Task? _initTask;

    public IReadOnlyList<LanguageOption> Languages => _languages;
    public string CurrentCulture { get; private set; } = "zh-CN";
    public bool IsRtl { get; private set; }
    public TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.Local;
    public event Action? Changed;

    private sealed class BrowserTimeZoneInfo
    {
        public string? Id { get; set; }
        public int OffsetMinutes { get; set; }
    }

    public string this[string key] =>
        _bundle.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : key;

    public string T(string key, string fallback) =>
        _bundle.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;

    public string Format(string key, string fallback, params object[] args)
    {
        var template = T(key, fallback);
        if (args.Length == 0) return template;
        try { return string.Format(CultureInfo.CurrentCulture, template, args); }
        catch (FormatException) { return template; }
    }

    public DateTime ToLocalTime(DateTime utc)
    {
        var normalized = utc.Kind switch
        {
            DateTimeKind.Utc => utc,
            DateTimeKind.Local => utc.ToUniversalTime(),
            // SQLite / EF Core 读出的 DateTime.Kind 为 Unspecified，按后端约定统一视为 UTC
            _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        };
        return TimeZoneInfo.ConvertTimeFromUtc(normalized, TimeZone);
    }

    public string FormatTime(DateTime utc, string format = "g") =>
        ToLocalTime(utc).ToString(format, CultureInfo.CurrentCulture);

    public string FormatTime(DateTime? utc, string format = "g", string empty = "—") =>
        utc is null ? empty : FormatTime(utc.Value, format);

    public string FormatTime(DateTimeOffset utc, string format = "g") =>
        TimeZoneInfo.ConvertTime(utc, TimeZone).ToString(format, CultureInfo.CurrentCulture);

    public string FormatTime(DateTimeOffset? utc, string format = "g", string empty = "—") =>
        utc is null ? empty : FormatTime(utc.Value, format);

    public Task InitializeAsync(CancellationToken ct = default)
    {
        _initTask ??= InitializeCoreAsync(ct);
        return _initTask;
    }

    private async Task InitializeCoreAsync(CancellationToken ct)
    {
        await DetectBrowserTimeZoneAsync(ct);
        await LoadLanguagesAsync(ct);

        string? saved = null;
        try
        {
            saved = await js.InvokeAsync<string?>("localStorage.getItem", ct, StorageKey);
        }
        catch { /* 预渲染或无 JS 环境忽略 */ }

        var initial = !string.IsNullOrWhiteSpace(saved) &&
                      _languages.Any(l => string.Equals(l.Culture, saved, StringComparison.OrdinalIgnoreCase))
            ? saved!
            : (_languages.FirstOrDefault(l => l.IsDefault)?.Culture ?? "zh-CN");

        await SetCultureAsync(initial, persist: false, ct);
    }

    public async Task LoadLanguagesAsync(CancellationToken ct = default)
    {
        try
        {
            var http = httpClientFactory.CreateClient("api");
            var list = await http.GetDataAsync<LanguageOption[]>("api/localization/languages", ct);
            if (list is { Length: > 0 })
                _languages = list;
        }
        catch
        {
            _languages = FallbackLanguages;
        }
    }

    public async Task SetCultureAsync(string culture, bool persist = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(culture)) return;
        var target = culture.Trim();
        CurrentCulture = target;

        var lang = _languages.FirstOrDefault(l => string.Equals(l.Culture, target, StringComparison.OrdinalIgnoreCase));
        IsRtl = lang?.Rtl ?? false;

        try
        {
            var info = CultureInfo.GetCultureInfo(target);
            CultureInfo.CurrentCulture = info;
            CultureInfo.CurrentUICulture = info;
            LocaleProvider.SetLocale(target);
        }
        catch { /* 非标准文化名忽略 */ }

        await FetchBundleAsync(target, ct);

        if (persist)
        {
            try { await js.InvokeVoidAsync("localStorage.setItem", ct, StorageKey, target); }
            catch { }
        }

        try
        {
            await js.InvokeVoidAsync("document.documentElement.setAttribute", ct, "dir", IsRtl ? "rtl" : "ltr");
            await js.InvokeVoidAsync("document.documentElement.setAttribute", ct, "lang", target);
        }
        catch { }

        Changed?.Invoke();
    }

    public async Task RefreshBundleAsync(CancellationToken ct = default)
    {
        await LoadLanguagesAsync(ct);
        await FetchBundleAsync(CurrentCulture, ct);
        Changed?.Invoke();
    }

    private async Task DetectBrowserTimeZoneAsync(CancellationToken ct)
    {
        try
        {
            var info = await js.InvokeAsync<BrowserTimeZoneInfo?>("sfAdmin.getTimeZoneInfo", ct);
            if (info is null) return;

            if (!string.IsNullOrWhiteSpace(info.Id) && TimeZoneInfo.TryFindSystemTimeZoneById(info.Id, out var tz))
            {
                TimeZone = tz;
                return;
            }

            var offset = TimeSpan.FromMinutes(info.OffsetMinutes);
            var sign = offset >= TimeSpan.Zero ? "+" : "-";
            var label = $"UTC{sign}{offset.Duration():hh\\:mm}";
            TimeZone = TimeZoneInfo.CreateCustomTimeZone(info.Id ?? label, offset, label, label);
        }
        catch { /* 预渲染或无 JS 环境保持本机默认时区 */ }
    }

    private async Task FetchBundleAsync(string culture, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient("api");
            var dict = await http.GetDataAsync<Dictionary<string, string>>(
                $"api/localization/bundle?culture={Uri.EscapeDataString(culture)}", ct);
            if (dict is { Count: > 0 })
                _bundle = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
        }
        catch { /* 多语言模块未加载时保持已有/空词典 */ }
    }
}
