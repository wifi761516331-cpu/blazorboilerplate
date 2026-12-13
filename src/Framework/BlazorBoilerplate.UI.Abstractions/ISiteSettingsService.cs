namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 跨端站点外观与基础配置服务（Server / WASM 共用）：
/// 从 Platform.Settings 加载并在修改保存后即时广播，使「系统设置」页与实际界面配置实时一致。
/// </summary>
public interface ISiteSettingsService
{
    string SiteTitle { get; }
    string Copyright { get; }
    string NavTheme { get; }
    string Layout { get; }
    string PrimaryColor { get; }

    event Action? Changed;

    Task LoadAsync(CancellationToken ct = default);
    void Apply(string key, string value);
}

