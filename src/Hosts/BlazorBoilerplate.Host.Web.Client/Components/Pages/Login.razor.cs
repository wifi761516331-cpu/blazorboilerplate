using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages;

/// <summary>登录页：经同源 fetch 提交到 Web 宿主 BFF 端点，成功后整页回跳目标页或首页。</summary>
public partial class Login
{
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private SetupApiClient SetupApi { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "returnUrl")]
    public string? ReturnUrl { get; set; }

    [SupplyParameterFromQuery(Name = "expired")]
    public string? Expired { get; set; }

    private sealed class LoginInput
    {
        public string Email { get; set; } = "";
        public string Password { get; set; } = "";
        public bool RememberMe { get; set; } = true;
    }

    private sealed class FetchResult
    {
        public bool Ok { get; set; }
        public int Status { get; set; }
        public string? Data { get; set; }
    }

    private readonly LoginInput _input = new();
    private bool _busy;
    private string? _error;

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;

        // 已登录直接跳回目标页（expired=1 场景下禁止自动回跳，防止形成重定向循环）
        if (string.IsNullOrEmpty(Expired))
        {
            var auth = await AuthState.GetAuthenticationStateAsync();
            if (auth.User.Identity?.IsAuthenticated == true)
            {
                Nav.NavigateTo(SafeReturnUrl(), forceLoad: true);
                return;
            }
        }

        // 系统未安装时引导进入首装向导，避免停在登录页报错
        try
        {
            var status = await SetupApi.GetStatusAsync();
            if (status is { Installed: false })
            {
                Nav.NavigateTo("/setup", replace: true);
            }
        }
        catch { /* API 不可达时保留登录页 */ }
    }

    private async Task SignInAsync()
    {
        if (string.IsNullOrWhiteSpace(_input.Email) || string.IsNullOrWhiteSpace(_input.Password))
        {
            _error = "请输入管理员邮箱和密码";
            return;
        }

        _busy = true;
        _error = null;
        try
        {
            var result = await JS.InvokeAsync<FetchResult>("sfAdmin.postJson",
                "/api/webauth/login", new { email = _input.Email.Trim(), password = _input.Password });
            if (!result.Ok)
            {
                if (result.Status == 423)
                {
                    Nav.NavigateTo("/setup", forceLoad: true);
                    return;
                }

                using var doc = JsonDocument.Parse(result.Data ?? "{}");
                _error = doc.RootElement.TryGetProperty("error", out var e)
                    ? e.GetString() ?? "登录失败"
                    : "邮箱或密码错误";
                return;
            }

            Nav.NavigateTo(SafeReturnUrl(), forceLoad: true);
        }
        catch (Exception ex)
        {
            _error = $"无法连接认证服务：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    private string SafeReturnUrl()
    {
        if (string.IsNullOrWhiteSpace(ReturnUrl))
            return "/";
        // 仅允许站内相对路径，防止开放重定向
        return ReturnUrl.StartsWith('/') && !ReturnUrl.StartsWith("//") && !ReturnUrl.StartsWith("/login", StringComparison.OrdinalIgnoreCase)
            ? ReturnUrl
            : "/";
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
