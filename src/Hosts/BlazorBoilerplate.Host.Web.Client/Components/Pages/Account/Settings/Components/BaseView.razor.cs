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
using System.Net.Http.Headers;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BlazorBoilerplate.Host.Web.Client.Components.Pages.Account.Settings;

public partial class BaseView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class ProfileDto
    {
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string AvatarUrl { get; set; } = "/assets/avatar.svg";
        public string Signature { get; set; } = "";
        public string Country { get; set; } = "China";
        public string Address { get; set; } = "";
        public string Phone { get; set; } = "";
    }

    private sealed record RegionDto(string Code, string DisplayName, string EnglishName);
    private sealed class UploadedFileDto { public Guid Id { get; set; } public string? Key { get; set; } public string? Url { get; set; } }

    [Inject] private AccountStateService AccountState { get; set; } = default!;

    private ProfileDto _profile = new();
    private List<RegionDto> _regions = [];
    private string _avatarUrl = AccountStateService.DefaultAvatarUrl;
    private bool _loading = true;
    private bool _saving;
    private bool _uploading;

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        await Task.WhenAll(LoadRegionsAsync(), LoadProfileAsync());
    }

    private async Task LoadRegionsAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _regions = await http.GetDataAsync<List<RegionDto>>("api/account/regions") ?? [];
        }
        catch
        {
            _regions = [new("CN", "中国", "China")];
        }
    }

    private async Task LoadProfileAsync()
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var dto = await http.GetDataAsync<ProfileDto>("api/account/profile");
            if (dto is not null)
            {
                if (string.Equals(dto.Country, "China", StringComparison.OrdinalIgnoreCase))
                    dto.Country = "CN";
                _profile = dto;
                _avatarUrl = string.IsNullOrWhiteSpace(dto.AvatarUrl) ? AccountStateService.DefaultAvatarUrl : dto.AvatarUrl;
                AccountState.SetAvatarUrl(_avatarUrl);
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载个人资料失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task HandleFinishAsync()
    {
        if (string.IsNullOrWhiteSpace(_profile.DisplayName))
        {
            _ = Message.WarningAsync("显示名不能为空");
            return;
        }
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var resp = await http.PutAsJsonAsync("api/account/profile", new
            {
                displayName = _profile.DisplayName,
                signature = _profile.Signature,
                country = _profile.Country,
                address = _profile.Address,
                phone = _profile.Phone
            }, JsonOptions);
            if (resp.IsSuccessStatusCode)
            {
                // 静默刷新 BFF Cookie 票据中的最新 DisplayName
                try { await JS.InvokeAsync<object>("sfAdmin.postJson", "/api/webauth/refresh", new { }); } catch { }
                _ = Message.SuccessAsync("基本信息已更新");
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

    private async Task OnAvatarSelectedAsync(InputFileChangeEventArgs e)
    {
        var file = e.File;
        if (file is null) return;
        if (file.Size > 2 * 1024 * 1024)
        {
            _ = Message.WarningAsync("头像图片大小不能超过 2 MB");
            return;
        }

        _uploading = true;
        try
        {
            using var content = new MultipartFormDataContent();
            await using var stream = file.OpenReadStream(2 * 1024 * 1024);
            using var streamContent = new StreamContent(stream);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
            content.Add(streamContent, "file", file.Name);

            var http = HttpClientFactory.CreateClient("api");
            // 统一复用文件模块的 /api/files/upload 接口上传，再将返回的 URL 保存到个人资料
            var uploadResp = await http.PostAsync("api/files/upload?scene=avatar", content);
            if (!uploadResp.IsSuccessStatusCode)
            {
                _ = Message.ErrorAsync($"头像上传失败：{await uploadResp.ReadApiErrorAsync()}");
                return;
            }

            var uploadBody = await uploadResp.Content.ReadAsStringAsync();
            var uploadWrapped = JsonSerializer.Deserialize<ApiResult<UploadedFileDto>>(uploadBody, JsonOptions);
            var avatarUrl = uploadWrapped?.Data?.Url;
            if (string.IsNullOrWhiteSpace(avatarUrl))
            {
                _ = Message.ErrorAsync("头像上传失败：未返回文件访问地址");
                return;
            }

            var saveResp = await http.PutAsJsonAsync("api/account/avatar", new { avatarUrl });
            if (saveResp.IsSuccessStatusCode)
            {
                _avatarUrl = avatarUrl;
                // 写入共享状态，顶栏等订阅组件即时刷新（同一 Scoped 实例）。
                AccountState.SetAvatarUrl(avatarUrl);
                _ = Message.SuccessAsync("头像已更新");
            }
            else
            {
                _ = Message.ErrorAsync($"头像保存失败：{await saveResp.ReadApiErrorAsync()}");
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"头像上传失败：{ex.Message}");
        }
        finally
        {
            _uploading = false;
        }
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}
