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

public partial class SecurityView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record SecurityItem(string Key, string Title, string Description);

    private sealed class ProfileSecurityDto
    {
        public string Phone { get; set; } = "";
        public string BackupEmail { get; set; } = "";
        public string SecurityQuestion { get; set; } = "";
        public bool HasSecurityQuestion { get; set; }
        public bool MfaEnabled { get; set; }
        public string MfaSecret { get; set; } = "";
    }

    private sealed class PasswordForm
    {
        public string CurrentPassword { get; set; } = "";
        public string NewPassword { get; set; } = "";
        public string ConfirmPassword { get; set; } = "";
    }

    private sealed class SecurityForm
    {
        public string Phone { get; set; } = "";
        public string BackupEmail { get; set; } = "";
        public string SecurityQuestion { get; set; } = "";
        public string SecurityAnswer { get; set; } = "";
        public bool MfaEnabled { get; set; }
    }

    private ProfileSecurityDto _state = new();
    private PasswordForm _pwdForm = new();
    private SecurityForm _secForm = new();
    private string? _activeModal;
    private bool _loading = true;
    private bool _saving;

    private SecurityItem[] Items =>
    [
        new("password", L.T("account.settings.sec.password", "账户密码"), L.T("account.settings.sec.passwordDesc", "已使用 PBKDF2 强哈希加密存储，建议定期更换")),
        new("phone", L.T("account.settings.sec.phone", "密保手机"), string.IsNullOrWhiteSpace(_state.Phone) ? L.T("account.settings.sec.unbound", "未绑定") : MaskPhone(_state.Phone)),
        new("question", L.T("account.settings.sec.question", "密保问题"), _state.HasSecurityQuestion ? _state.SecurityQuestion : L.T("account.settings.sec.unbound", "未绑定")),
        new("backupEmail", L.T("account.settings.sec.backupEmail", "备用邮箱"), string.IsNullOrWhiteSpace(_state.BackupEmail) ? L.T("account.settings.sec.unbound", "未绑定") : _state.BackupEmail),
        new("mfa", L.T("account.settings.sec.mfa", "MFA 设备"), _state.MfaEnabled ? $"TOTP: {_state.MfaSecret}" : L.T("account.settings.sec.unbound", "未绑定"))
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
            _state = await http.GetDataAsync<ProfileSecurityDto>("api/account/profile") ?? new();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载安全设置失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    private RenderFragment[] ActionsFor(SecurityItem item) =>
    [
        builder =>
        {
            builder.OpenElement(0, "a");
            builder.AddAttribute(1, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, () => OpenModal(item.Key)));
            builder.AddContent(2, L.T("common.edit", "编辑"));
            builder.CloseElement();
        }
    ];

    private void OpenModal(string key)
    {
        _pwdForm = new PasswordForm();
        _secForm = new SecurityForm
        {
            Phone = _state.Phone,
            BackupEmail = _state.BackupEmail,
            SecurityQuestion = _state.SecurityQuestion,
            MfaEnabled = _state.MfaEnabled
        };
        _activeModal = key;
    }

    private void CloseModal() => _activeModal = null;

    private async Task SavePasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(_pwdForm.CurrentPassword) || string.IsNullOrWhiteSpace(_pwdForm.NewPassword))
        {
            _ = Message.WarningAsync("请填写原密码和新密码");
            return;
        }
        if (_pwdForm.NewPassword != _pwdForm.ConfirmPassword)
        {
            _ = Message.WarningAsync("两次输入的新密码不一致");
            return;
        }
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var res = await http.PostApiAsync("api/account/change-password", new
            {
                currentPassword = _pwdForm.CurrentPassword,
                newPassword = _pwdForm.NewPassword
            });
            if (res.Success)
            {
                CloseModal();
                _ = Message.SuccessAsync("账户密码修改成功");
            }
            else
            {
                _ = Message.ErrorAsync($"修改失败：{res.Message}");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    private Task SavePhoneAsync() => PutSecurityAsync(new { phone = _secForm.Phone }, "密保手机已更新");
    private Task SaveBackupEmailAsync() => PutSecurityAsync(new { backupEmail = _secForm.BackupEmail }, "备用邮箱已更新");
    private Task SaveMfaAsync() => PutSecurityAsync(new { mfaEnabled = _secForm.MfaEnabled }, _secForm.MfaEnabled ? "MFA 已开启" : "MFA 已关闭");

    private async Task SaveQuestionAsync()
    {
        if (string.IsNullOrWhiteSpace(_secForm.SecurityQuestion) || string.IsNullOrWhiteSpace(_secForm.SecurityAnswer))
        {
            _ = Message.WarningAsync("请填写密保问题与答案");
            return;
        }
        await PutSecurityAsync(new { securityQuestion = _secForm.SecurityQuestion, securityAnswer = _secForm.SecurityAnswer }, "密保问题已更新");
    }

    private async Task PutSecurityAsync(object payload, string successMsg)
    {
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync("api/account/security", payload, JsonOptions);
            if (resp.IsSuccessStatusCode)
            {
                CloseModal();
                _ = Message.SuccessAsync(successMsg);
                await LoadAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"保存失败（HTTP {(int)resp.StatusCode}）");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    private static string MaskPhone(string phone) =>
        phone.Length >= 7 ? $"{phone[..3]}****{phone[^4..]}" : phone;

    private static string ExtractError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e))
                return e.GetString() ?? body;
        }
        catch { }
        return body;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
