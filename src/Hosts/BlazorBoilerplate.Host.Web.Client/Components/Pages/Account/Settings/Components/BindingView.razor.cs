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

public partial class BindingView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record BindingProviderVm(string Key, string Title, string Icon, string Color);
    private sealed record BindingDto(string Provider, string AccountName, DateTime BoundAtUtc);
    private sealed class ProfileBindingsDto { public BindingDto[] Bindings { get; set; } = []; }
    private sealed class BindFormModel { public string AccountName { get; set; } = ""; }

    private BindingProviderVm[] Providers =>
    [
        new("dingding", L.T("account.settings.bind.dingding", "钉钉账号"), "dingding", "#2eabff"),
        new("wechat", L.T("account.settings.bind.wechat", "企业微信"), "wechat", "#52c41a"),
        new("github", L.T("account.settings.bind.github", "GitHub"), "github", "#24292e")
    ];

    private Dictionary<string, BindingDto> _bound = new(StringComparer.OrdinalIgnoreCase);
    private BindingProviderVm? _bindingTarget;
    private BindFormModel _bindModel = new();
    private bool _loading = true;
    private bool _saving;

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
            var dto = await http.GetDataAsync<ProfileBindingsDto>("api/account/profile");
            _bound = (dto?.Bindings ?? []).ToDictionary(b => b.Provider, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载绑定信息失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    private string GetDescription(BindingProviderVm p) =>
        _bound.TryGetValue(p.Key, out var b)
            ? $"{b.AccountName} ({L.FormatTime(b.BoundAtUtc, "yyyy-MM-dd HH:mm")})"
            : L.T("account.settings.sec.unbound", "未绑定");

    private RenderFragment[] ActionsFor(BindingProviderVm item)
    {
        if (_bound.ContainsKey(item.Key))
        {
            return
            [
                builder =>
                {
                    builder.OpenComponent<Popconfirm>(0);
                    builder.AddAttribute(1, "Title", $"{L.T("account.settings.bind.unbind", "解绑")} {item.Title}?");
                    builder.AddAttribute(2, "OkText", L.T("common.confirm", "确定"));
                    builder.AddAttribute(3, "CancelText", L.T("common.cancel", "取消"));
                    builder.AddAttribute(4, "OnConfirm", EventCallback.Factory.Create<MouseEventArgs>(this, () => UnbindAsync(item)));
                    builder.AddAttribute(5, "ChildContent", (RenderFragment)(child =>
                    {
                        child.OpenElement(0, "a");
                        child.AddAttribute(1, "style", "color: #ff4d4f;");
                        child.AddContent(2, L.T("account.settings.bind.unbind", "解绑"));
                        child.CloseElement();
                    }));
                    builder.CloseComponent();
                }
            ];
        }
        return
        [
            builder =>
            {
                builder.OpenElement(0, "a");
                builder.AddAttribute(1, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, () => OpenBind(item)));
                builder.AddContent(2, L.T("account.settings.bind.action", "绑定"));
                builder.CloseElement();
            }
        ];
    }

    private void OpenBind(BindingProviderVm item)
    {
        _bindModel = new BindFormModel();
        _bindingTarget = item;
    }

    private async Task ConfirmBindAsync()
    {
        if (_bindingTarget is null || string.IsNullOrWhiteSpace(_bindModel.AccountName))
        {
            _ = Message.WarningAsync("请输入外部账号标识");
            return;
        }
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync($"api/account/bindings/{_bindingTarget.Key}", new { accountName = _bindModel.AccountName }, JsonOptions);
            if (resp.IsSuccessStatusCode)
            {
                var title = _bindingTarget.Title;
                _bindingTarget = null;
                _ = Message.SuccessAsync($"已绑定{title}");
                await LoadAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"绑定失败（HTTP {(int)resp.StatusCode}）");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task UnbindAsync(BindingProviderVm item)
    {
        var http = HttpClientFactory.CreateClient("api");
        var resp = await http.DeleteAsync($"api/account/bindings/{item.Key}");
        if (resp.IsSuccessStatusCode)
        {
            _ = Message.SuccessAsync($"已解绑{item.Title}");
            await LoadAsync();
        }
        else
        {
            _ = Message.ErrorAsync($"解绑失败（HTTP {(int)resp.StatusCode}）");
        }
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
