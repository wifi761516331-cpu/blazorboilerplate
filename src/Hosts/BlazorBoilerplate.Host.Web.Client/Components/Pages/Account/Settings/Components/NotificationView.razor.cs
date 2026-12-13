using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Host.Web.Client;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Components;
using BlazorBoilerplate.Host.Web.Client.Components.Layout;
using BlazorBoilerplate.Host.Web.Client.Components.GlobalHeader;
using BlazorBoilerplate.Host.Web.Client.Components.Slots;
using BlazorBoilerplate.Host.Web.Client.Services;
using AntDesign;
using AntDesign.ProLayout;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages.Account.Settings;

public partial class NotificationView
{
    private const string Endpoint = "api/settings/my/notifications";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class PreferenceResponse { public string? Value { get; set; } }

    private sealed class NotifyPreferenceModel
    {
        public bool AccountMessages { get; set; } = true;
        public bool SystemMessages { get; set; } = true;
        public bool TodoTasks { get; set; } = true;
    }

    private sealed record NotifyItem(string Key, string Title, string Description, bool Enabled);

    private NotifyPreferenceModel _pref = new();
    private bool _loading = true;

    private NotifyItem[] Items =>
    [
        new("account", L.T("account.settings.notify.account", "账户安全与互动消息"), L.T("account.settings.notify.accountDesc", "其他用户的互动与账户安全事件将以站内信形式通知"), _pref.AccountMessages),
        new("system", L.T("account.settings.notify.system", "系统通知消息"), L.T("account.settings.notify.systemDesc", "系统公告与运行通知将以站内信形式通知"), _pref.SystemMessages),
        new("todo", L.T("account.settings.notify.todo", "待办与定时任务提醒"), L.T("account.settings.notify.todoDesc", "待办任务与调度提醒将以站内信形式通知"), _pref.TodoTasks)
    ];

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var resp = await http.GetDataAsync<PreferenceResponse>(Endpoint);
            if (!string.IsNullOrWhiteSpace(resp?.Value))
            {
                var parsed = JsonSerializer.Deserialize<NotifyPreferenceModel>(resp.Value, JsonOptions);
                if (parsed is not null)
                    _pref = parsed;
            }
        }
        catch { /* 保持默认全部开启 */ }
        finally
        {
            _loading = false;
        }
    }

    private RenderFragment[] ActionsFor(NotifyItem item) =>
    [
        builder =>
        {
            builder.OpenComponent<Switch>(0);
            builder.AddAttribute(1, "CheckedChildren", L.T("common.yes", "是"));
            builder.AddAttribute(2, "UnCheckedChildren", L.T("common.no", "否"));
            builder.AddAttribute(3, "Checked", item.Enabled);
            builder.AddAttribute(4, "OnChange", EventCallback.Factory.Create<bool>(this, (bool v) => OnToggleAsync(item.Key, v)));
            builder.CloseComponent();
        }
    ];

    private async Task OnToggleAsync(string key, bool enabled)
    {
        switch (key)
        {
            case "account": _pref.AccountMessages = enabled; break;
            case "system": _pref.SystemMessages = enabled; break;
            case "todo": _pref.TodoTasks = enabled; break;
        }

        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var json = JsonSerializer.Serialize(_pref, JsonOptions);
            var resp = await http.PutAsJsonAsync(Endpoint, new { value = json }, JsonOptions);
            if (resp.IsSuccessStatusCode)
                _ = Message.SuccessAsync("通知偏好已保存");
            else
                _ = Message.ErrorAsync($"保存失败（HTTP {(int)resp.StatusCode}）");
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"保存失败：{ex.Message}");
        }
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
