using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using static Microsoft.AspNetCore.Components.Web.RenderMode;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using AntDesign;
using AntDesign.ProLayout;
using BlazorBoilerplate.Abstractions;

namespace Platform.Notifications.Web.Components;

public partial class TopbarNoticeSlot
{
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private NoticeIconData[] _notifications = [];
    private NoticeIconData[] _messages = [];
    private NoticeIconData[] _events = [];
    private int _count;
    private DotNetObjectReference<TopbarNoticeSlot>? _selfRef;
    private static readonly TimeSpan PollFallbackInterval = TimeSpan.FromSeconds(60);
    private PeriodicTimer? _pollTimer;
    private CancellationTokenSource? _pollCts;

    private sealed class NotificationItemDto
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public bool IsRead { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
    }

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        await LoadNoticesAsync();
        await StartRealtimeAsync();
        StartPollFallback();
    }

    private async Task StartRealtimeAsync()
    {
        try
        {
            _selfRef = DotNetObjectReference.Create(this);
            // 首帧渲染后 JS 已就绪；Server/WASM 双端均通过 IJSRuntime 调用（双端范式）
            await JS.InvokeVoidAsync("sfNotificationHub.startWithDotNet", _selfRef);
        }
        catch (Exception)
        {
            // JS 未就绪 / 未登录 401 / 代理不可达：静默降级，靠轮询兜底
            _selfRef?.Dispose();
            _selfRef = null;
        }
    }

    /// <summary>平台底层 SignalR 通道推送到本组件（由 notificationHub.js 回调）。</summary>
    [JSInvokable]
    public async Task OnNotificationReceived(JsonElement notification)
    {
        // 收到实时通知：刷新账本角标 + AntDesign 轻提示（不阻塞 UI）
        await InvokeAsync(async () =>
        {
            await LoadNoticesAsync();
            StateHasChanged();
        });
        try
        {
            var title = notification.TryGetProperty("title", out var t) ? t.GetString() : "新通知";
            var level = notification.TryGetProperty("level", out var lv) && lv.TryGetInt32(out var n)
                ? n : 0;
            var message = $"{title}";
            switch (level)
            {
                case 2: _ = MessageService.WarningAsync(message); break;
                case 3: _ = MessageService.ErrorAsync(message); break;
                case 1: _ = MessageService.SuccessAsync(message); break;
                default: _ = MessageService.InfoAsync(message); break;
            }
        }
        catch { /* 载荷解析失败不影响刷新 */ }
    }

    private void StartPollFallback()
    {
        _pollCts = new CancellationTokenSource();
        _pollTimer = new PeriodicTimer(PollFallbackInterval);
        _ = Task.Run(async () =>
        {
            try
            {
                while (await _pollTimer.WaitForNextTickAsync(_pollCts.Token))
                    await InvokeAsync(LoadNoticesAsync);
            }
            catch (OperationCanceledException) { }
        });
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task LoadNoticesAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var page = await client.GetPagedAsync<NotificationItemDto>(
                ODataQueryUrl.Build("api/notifications", 1, 20));
            var list = page.Items;

            _notifications = list
                .Select(n => new NoticeIconData
                {
                    Key = n.Id.ToString("N"),
                    Title = n.Title,
                    Description = n.Content,
                    Datetime = TimeZoneInfo.ConvertTime(n.CreatedAtUtc, TimeZoneInfo.Local).DateTime,
                    Read = n.IsRead
                })
                .ToArray();

            _count = list.Count(n => !n.IsRead);
        }
        catch
        {
            _notifications = [];
            _count = 0;
        }
    }

    private Task HandleClear(string key)
    {
        switch (key)
        {
            case "notification":
                _notifications = [];
                _count = 0;
                break;
            case "message":
                _messages = [];
                break;
            case "event":
                _events = [];
                break;
        }
        _ = MessageService.SuccessAsync(L.T("notifications.cleared", "已清空通知"));
        return Task.CompletedTask;
    }

    private Task HandleViewMore(string key)
    {
        Nav.NavigateTo("/notifications");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        L.Changed -= OnLocalizationChanged;
        _pollCts?.Cancel();
        _pollCts?.Dispose();
        _pollTimer?.Dispose();
        _selfRef?.Dispose();
    }
}
