using AntDesign;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages.Account.Settings;

public partial class Index
{
    private static readonly string[] _menuKeys = ["base", "security", "binding", "notification"];

    private string _selectKey = "base";

    protected override void OnInitialized()
    {
        L.Changed += OnLocalizationChanged;
    }

    private string GetMenuTitle(string key) => key switch
    {
        "base" => L.T("account.settings.basic", "基本设置"),
        "security" => L.T("account.settings.security", "安全设置"),
        "binding" => L.T("account.settings.binding", "账号绑定"),
        "notification" => L.T("account.settings.notification", "新消息通知"),
        _ => key
    };

    private void SelectKey(MenuItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.Key) && Array.IndexOf(_menuKeys, item.Key) >= 0)
            _selectKey = item.Key;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}

