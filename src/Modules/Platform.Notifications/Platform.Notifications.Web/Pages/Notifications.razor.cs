using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Notifications.Web.Pages;

/// <summary>
/// 通知中心页交互逻辑（code-behind）。
/// BB 双端范式：服务端分页查询（GetPagedAsync），渲染模式无关；
/// 提示与错误统一走 IMessageService。
/// </summary>
public partial class Notifications
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<NotificationDto> NotificationsSource = new(
        "api/notifications", new(["Level", "Title", "Channel", "IsRead", "CreatedAtUtc"]));
    private static readonly ODataTableSource<ChannelDto> ChannelsSource = new(
        "api/notifications/channels", new(["Name", "Type", "Target", "Enabled", "CreatedAtUtc"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _notifSorts = [];
    private List<ODataColumnFilter> _notifFilters = [];
    private List<ODataSort> _channelSorts = [];
    private List<ODataColumnFilter> _channelFilters = [];
    protected bool Can(string perm) => _user.HasPermission(perm);

    protected List<NotificationDto> _notifications = [];
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;

    protected List<ChannelDto> _channels = [];
    protected int _channelsPageIndex = 1;
    protected int _channelsPageSize = 10;
    protected int _channelsTotal;

    protected string _search = "";
    protected string _levelFilter = "";
    protected string _readFilter = "";
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _saving;
    protected int _unreadCount;

    // ---- 发送通知弹层 ----
    protected bool _showCreate;
    protected string _draftTitle = "";
    protected string _draftContent = "";
    protected string _draftLevelText = "Info";

    // ---- 渠道编辑弹层 ----
    protected bool _showChannel;
    protected Guid? _editingChannelId;
    protected string _channelDraftName = "";
    protected string _channelDraftTypeText = "Email";
    protected string _channelDraftTarget = "";
    protected bool _channelDraftEnabled = true;

    protected static readonly (string Text, string Value)[] LevelOptions =
        [("提示 Info", "Info"), ("成功 Success", "Success"), ("警告 Warning", "Warning"), ("错误 Error", "Error")];

    protected static readonly (string Text, string Value)[] ReadFilterOptions =
        [("全部状态", ""), ("未读", "unread"), ("已读", "read")];

    protected static readonly (string Text, string Value)[] ChannelTypeOptions =
        [("邮件 Email", "Email"), ("短信 Sms", "Sms"), ("Webhook", "Webhook")];

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        var auth = await AuthState.GetAuthenticationStateAsync();
        _user = auth.User;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task RefreshAsync() => await LoadAsync();

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var filters = new List<string>();
            if (!string.IsNullOrWhiteSpace(_search))
                filters.Add(ODataQueryUrl.ContainsAny(_search, "Title", "Content"));
            if (!string.IsNullOrWhiteSpace(_levelFilter))
                filters.Add($"Level eq {LevelValue(_levelFilter)}");
            if (_readFilter == "unread")
                filters.Add("IsRead eq false");
            else if (_readFilter == "read")
                filters.Add("IsRead eq true");

            var notifPage = await NotificationsSource.LoadAsync(client, new(_pageIndex, _pageSize, _notifSorts, filters, _notifFilters), CancellationToken.None);
            _notifications = [.. notifPage.Items];
            _total = (int)notifPage.TotalCount;

            var channelPage = await ChannelsSource.LoadAsync(client, new(_channelsPageIndex, _channelsPageSize, _channelSorts, null, _channelFilters), CancellationToken.None);
            _channels = [.. channelPage.Items];
            _channelsTotal = (int)channelPage.TotalCount;

            _unreadCount = _notifications.Count(n => !n.IsRead);
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _notifications = [];
            _total = 0;
            _channels = [];
            _channelsTotal = 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _notifications = [];
            _total = 0;
            _channels = [];
            _channelsTotal = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _notifications = [];
            _total = 0;
            _channels = [];
            _channelsTotal = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task OnNotificationsTableChangeAsync(QueryModel<NotificationDto> query)
    {
        _pageIndex = query.PageIndex;
        _pageSize = query.PageSize;
        _notifSorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _notifFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadAsync();
    }

    protected async Task OnChannelsTableChangeAsync(QueryModel<ChannelDto> query)
    {
        _channelsPageIndex = query.PageIndex;
        _channelsPageSize = query.PageSize;
        _channelSorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _channelFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadAsync();
    }

    protected async Task OnSearchChanged(string value)
    {
        _search = value ?? "";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnLevelFilterChanged(string value)
    {
        _levelFilter = value ?? "";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnReadFilterChanged(string value)
    {
        _readFilter = value ?? "";
        _pageIndex = 1;
        await LoadAsync();
    }

    // ---- 通知操作 ----

    protected async Task MarkReadAsync(Guid id)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync($"api/notifications/{id}/read", ct: CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync("已标记为已读");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"操作失败：{ex.Message}");
        }
    }

    protected async Task MarkAllReadAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync("api/notifications/read-all", ct: CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync("已全部标记为已读");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"操作失败：{ex.Message}");
        }
    }

    protected async Task DeleteNotificationAsync(Guid id)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.DeleteApiAsync($"api/notifications/{id}", CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync("通知已删除");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    protected void OpenCreateDialog()
    {
        _draftTitle = "";
        _draftContent = "";
        _draftLevelText = "Info";
        _showCreate = true;
    }

    protected async Task ConfirmCreateAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync("api/notifications", new
            {
                title = _draftTitle,
                content = _draftContent,
                level = LevelValue(_draftLevelText),
                channel = "Web",
            }, CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync("通知已发送");
            _showCreate = false;
            _pageIndex = 1;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"发送失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }

    // ---- 渠道操作 ----

    protected void OpenChannelDialog(Guid? id)
    {
        _editingChannelId = id;
        _channelDraftName = "";
        _channelDraftTypeText = "Email";
        _channelDraftTarget = "";
        _channelDraftEnabled = true;
        _showChannel = true;
    }

    protected async Task OpenChannelDialogAsync(Guid id)
    {
        var channel = _channels.FirstOrDefault(c => c.Id == id);
        if (channel is null) return;
        _editingChannelId = id;
        _channelDraftName = channel.Name;
        _channelDraftTypeText = ChannelText(channel.Type);
        _channelDraftTarget = channel.Target;
        _channelDraftEnabled = channel.Enabled;
        _showChannel = true;
        await Task.CompletedTask;
    }

    protected async Task ConfirmSaveChannelAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var typeValue = _editingChannelId is null ? ChannelTypeValue(_channelDraftTypeText) : _editingTypeValue;
            var res = await client.PostApiAsync("api/notifications/channels", new
            {
                id = _editingChannelId,
                name = _channelDraftName,
                type = typeValue,
                target = _channelDraftTarget,
                enabled = _channelDraftEnabled,
            }, CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync(_editingChannelId is null ? "渠道已创建" : "渠道已更新");
            _showChannel = false;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"保存失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }

    protected async Task ToggleChannelAsync(ChannelDto channel, bool enabled)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync("api/notifications/channels", new
            {
                id = channel.Id,
                name = channel.Name,
                type = channel.Type,
                target = channel.Target,
                enabled,
            }, CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                await LoadAsync();
                return;
            }
            _ = Message.SuccessAsync(enabled ? "渠道已启用" : "渠道已停用");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"操作失败：{ex.Message}");
        }
    }

    protected async Task DeleteChannelAsync(Guid id)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.DeleteApiAsync($"api/notifications/channels/{id}", CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync("渠道已删除");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    // ---- 展示辅助 ----

    /// <summary>渠道类型在编辑态的真实 int 值（编辑时类型不可变，取当前行数据）。</summary>
    private int _editingTypeValue => _channels.FirstOrDefault(c => c.Id == _editingChannelId)?.Type ?? 0;

    protected string TargetPlaceholder => _channelDraftTypeText switch
    {
        "Email" => "接收邮箱地址，如 ops@example.com",
        "Sms" => "接收手机号",
        _ => "Webhook URL，如 https://example.com/hooks/notify",
    };

    protected static TagColor LevelTagColor(int level) => level switch
    {
        1 => TagColor.Green,
        2 => TagColor.Orange,
        3 => TagColor.Red,
        _ => TagColor.Blue,
    };

    protected static string LevelText(int level) => level switch
    {
        1 => "Success",
        2 => "Warning",
        3 => "Error",
        _ => "Info",
    };

    protected static int LevelValue(string text) => text switch
    {
        "Success" => 1,
        "Warning" => 2,
        "Error" => 3,
        _ => 0,
    };

    protected static TagColor ChannelTagColor(int type) => type switch
    {
        0 => TagColor.Blue,
        1 => TagColor.Orange,
        2 => TagColor.Green,
        _ => TagColor.Default,
    };

    protected static string ChannelText(int type) => type switch
    {
        0 => "Email",
        1 => "Sms",
        2 => "Webhook",
        _ => "Email",
    };

    protected static int ChannelTypeValue(string text) => text switch
    {
        "Sms" => 1,
        "Webhook" => 2,
        _ => 0,
    };

    protected sealed class NotificationDto
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public int Level { get; set; }
        public string Channel { get; set; } = "";
        public bool IsRead { get; set; }
        public DateTime? ReadAt { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
    }

    protected sealed class ChannelDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public int Type { get; set; }
        public string Target { get; set; } = "";
        public bool Enabled { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
    }
}
