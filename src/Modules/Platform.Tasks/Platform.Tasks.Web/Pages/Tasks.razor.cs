using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Tasks.Web.Pages;

/// <summary>
/// 定时任务页交互逻辑（code-behind）。
/// BB 双端范式：服务端分页查询（OData），渲染模式无关；
/// 支持动态作业注册表、Cron 快捷预设与实时触发时间预览、Webhook 可视化参数及执行策略配置。
/// </summary>
public partial class Tasks
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<TaskDto> TasksSource = new(
        "api/tasks", new(["Name", "Description", "JobName", "Cron", "Enabled", "LastRunAt", "NextRunAt", "CreatedAtUtc"]));
    private static readonly ODataTableSource<TaskRunDto> RunsSource = new(
        "api/task-runs", new(["TaskName", "Trigger", "Success", "Message", "Attempt", "DurationMs", "StartedAt"]));

    protected static readonly (string Label, string Cron)[] CronPresets =
    [
        ("每分钟", "* * * * *"),
        ("每 5 分钟", "*/5 * * * *"),
        ("每 10 分钟", "*/10 * * * *"),
        ("每小时", "0 * * * *"),
        ("每天 02:00", "0 2 * * *"),
        ("每周一 09:00", "0 9 * * 1"),
        ("每月 1 号", "0 0 1 * *"),
    ];

    protected static readonly string[] HttpMethods = ["POST", "GET", "PUT", "DELETE", "PATCH"];

    private ClaimsPrincipal? _user;
    private List<ODataSort> _taskSorts = [];
    private List<ODataColumnFilter> _taskFilters = [];
    private List<ODataSort> _runSorts = [];
    private List<ODataColumnFilter> _runFilters = [];
    private CancellationTokenSource? _cronPreviewCts;

    protected bool Can(string perm) => _user.HasPermission(perm);

    protected List<TaskJobDescriptor> _jobs = [];
    protected int _defaultTimeoutSeconds = 60;
    protected int _defaultRetentionDays = 30;

    protected List<TaskDto> _tasks = [];
    protected int _pageIndex = 1;
    protected int _pageSize = 11;
    protected int _total;
    protected string _search = "";
    protected string _statusFilter = "all";

    // ---- 执行历史侧边抽屉 ----
    protected bool _showHistory;
    protected List<TaskRunDto> _runs = [];
    protected int _runsPageIndex = 1;
    protected int _runsPageSize = 10;
    protected int _runsTotal;

    protected string _filterTaskName = "";
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _loadingRuns;
    protected bool _saving;

    // ---- 任务编辑弹层 ----
    protected bool _showTask;
    protected Guid? _editingTaskId;
    protected string _taskDraftName = "";
    protected string _taskDraftDescription = "";
    protected string _taskDraftJobText = "heartbeat";
    protected string _taskDraftCron = "0 * * * *";
    protected string _taskDraftPayload = "";
    protected int _taskDraftTimeoutSeconds = 60;
    protected int _taskDraftMaxRetries;
    protected bool _taskDraftDisallowConcurrent = true;
    protected bool _taskDraftEnabled = true;

    // ---- Webhook 可视化表单字段 ----
    protected string _webhookMethod = "POST";
    protected string _webhookUrl = "";
    protected string _webhookBody = "";

    // ---- Cron 实时预览 ----
    protected bool _previewingCron;
    protected CronPreviewResult? _cronPreview;

    protected TaskJobDescriptor? SelectedJob =>
        _jobs.FirstOrDefault(j => string.Equals(j.Name, _taskDraftJobText, StringComparison.OrdinalIgnoreCase));

    protected bool IsWebhookJob =>
        string.Equals(_taskDraftJobText, "http-webhook", StringComparison.OrdinalIgnoreCase);

    protected bool ShowJsonPayloadEditor =>
        !IsWebhookJob && (!string.IsNullOrWhiteSpace(SelectedJob?.DefaultPayload) || !string.IsNullOrWhiteSpace(_taskDraftPayload));

    protected bool CanSaveTask =>
        !_saving
        && !string.IsNullOrWhiteSpace(_taskDraftName)
        && !string.IsNullOrWhiteSpace(_taskDraftCron)
        && (_cronPreview is null || _cronPreview.Valid)
        && (!IsWebhookJob || !string.IsNullOrWhiteSpace(_webhookUrl));

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        var auth = await AuthState.GetAuthenticationStateAsync();
        _user = auth.User;
        await Task.WhenAll(LoadJobsAsync(), LoadAsync());
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        L.Changed -= OnLocalizationChanged;
        _cronPreviewCts?.Cancel();
        _cronPreviewCts?.Dispose();
    }

    protected string GetJobDisplayName(string jobName) =>
        _jobs.FirstOrDefault(j => string.Equals(j.Name, jobName, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? jobName;

    protected static string JobIcon(string jobName) => jobName.ToLowerInvariant() switch
    {
        "heartbeat" => IconType.Outline.Heart,
        "http-webhook" => IconType.Outline.Api,
        "purge-task-runs" => IconType.Outline.Clear,
        "purge-audit-logs" => IconType.Outline.Delete,
        "system-health" => IconType.Outline.Dashboard,
        _ => IconType.Outline.ClockCircle
    };

    protected static string JobIconColor(string jobName) => jobName.ToLowerInvariant() switch
    {
        "heartbeat" => "#52c41a",
        "http-webhook" => "#1677ff",
        "purge-task-runs" => "#fa8c16",
        "purge-audit-logs" => "#cf1322",
        "system-health" => "#722ed1",
        _ => "#13c2c2"
    };

    protected static string JobIconBg(string jobName) => jobName.ToLowerInvariant() switch
    {
        "heartbeat" => "#f6ffed",
        "http-webhook" => "#e6f4ff",
        "purge-task-runs" => "#fff7e6",
        "purge-audit-logs" => "#fff1f0",
        "system-health" => "#f9f0ff",
        _ => "#e6fffb"
    };

    private async Task LoadJobsAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.GetApiAsync<List<TaskJobDescriptor>>("api/tasks/jobs", CancellationToken.None);
            if (res.Success && res.Data is { Count: > 0 } list)
            {
                _jobs = list;
                return;
            }
        }
        catch
        {
            // 回退默认内置作业列表，避免阻塞页面渲染
        }

        if (_jobs.Count == 0)
            _jobs = [new("heartbeat", "系统心跳", "轻量进程存活检测。", "")];
    }

    protected async Task RefreshAsync()
    {
        if (_showHistory)
            await Task.WhenAll(LoadAsync(), LoadRunsAsync());
        else
            await LoadAsync();
    }

    protected async Task OnSearchAsync()
    {
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnStatusFilterChangedAsync(string value)
    {
        _statusFilter = value ?? "all";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnPageChangedAsync(PaginationEventArgs args)
    {
        _pageIndex = args.Page;
        _pageSize = args.PageSize;
        await LoadAsync();
    }

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var extraFilters = new List<string>();
            if (!string.IsNullOrWhiteSpace(_search))
                extraFilters.Add(ODataQueryUrl.ContainsAny(_search, "Name", "JobName", "Description"));
            if (_statusFilter == "enabled")
                extraFilters.Add("Enabled eq true");
            else if (_statusFilter == "disabled")
                extraFilters.Add("Enabled eq false");

            var page = await TasksSource.LoadAsync(
                client,
                new(_pageIndex, _pageSize, _taskSorts, extraFilters.Count > 0 ? extraFilters : null, _taskFilters),
                CancellationToken.None);
            _tasks = [.. page.Items];
            _total = (int)page.TotalCount;
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _tasks = [];
            _total = 0;
            _runs = [];
            _runsTotal = 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _tasks = [];
            _total = 0;
            _runs = [];
            _runsTotal = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _tasks = [];
            _total = 0;
            _runs = [];
            _runsTotal = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task LoadRunsAsync()
    {
        _loadingRuns = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var filters = string.IsNullOrWhiteSpace(_filterTaskName)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_filterTaskName, "TaskName") };
            var page = await RunsSource.LoadAsync(client, new(_runsPageIndex, _runsPageSize, _runSorts, filters, _runFilters), CancellationToken.None);
            _runs = [.. page.Items];
            _runsTotal = (int)page.TotalCount;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载执行历史失败：{ex.Message}");
            _runs = [];
            _runsTotal = 0;
        }
        finally
        {
            _loadingRuns = false;
        }
    }

    protected async Task OnTasksTableChangeAsync(QueryModel<TaskDto> query)
    {
        _pageIndex = query.PageIndex;
        _pageSize = query.PageSize;
        _taskSorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _taskFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadAsync();
    }

    protected async Task OnRunsTableChangeAsync(QueryModel<TaskRunDto> query)
    {
        _runsPageIndex = query.PageIndex;
        _runsPageSize = query.PageSize;
        _runSorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _runFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadRunsAsync();
    }

    protected async Task OpenHistoryDrawerAsync(string? taskName)
    {
        _filterTaskName = taskName ?? "";
        _runsPageIndex = 1;
        _showHistory = true;
        await LoadRunsAsync();
    }

    protected void CloseHistoryDrawer() => _showHistory = false;

    protected async Task ClearRunTaskFilterAsync()
    {
        _filterTaskName = "";
        _runsPageIndex = 1;
        await LoadRunsAsync();
    }

    // ---- 任务操作 ----

    protected async Task ToggleTaskAsync(TaskDto task, bool enabled)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync($"api/tasks/{task.Id}/toggle", new { enabled }, CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                await LoadAsync();
                return;
            }
            _ = Message.SuccessAsync(enabled ? $"任务「{task.Name}」已启用" : $"任务「{task.Name}」已停用");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"操作失败：{ex.Message}");
        }
    }

    protected async Task RunNowAsync(Guid id, string name)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.PostApiAsync($"api/tasks/{id}/run", ct: CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync($"任务「{name}」已执行");
            await Task.WhenAll(LoadAsync(), LoadRunsAsync());
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"执行失败：{ex.Message}");
        }
    }

    protected async Task DeleteTaskAsync(Guid id, string name)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.DeleteApiAsync($"api/tasks/{id}", CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync($"任务「{name}」已删除");
            await Task.WhenAll(LoadAsync(), LoadRunsAsync());
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    protected async Task OpenCreateDialogAsync()
    {
        await LoadTaskConfigAsync();
        _editingTaskId = null;
        _taskDraftName = "";
        _taskDraftDescription = "";
        _taskDraftJobText = _jobs.FirstOrDefault()?.Name ?? "heartbeat";
        _taskDraftCron = "0 * * * *";
        _taskDraftTimeoutSeconds = _defaultTimeoutSeconds;
        _taskDraftMaxRetries = 0;
        _taskDraftDisallowConcurrent = true;
        _taskDraftEnabled = true;
        ApplyDefaultPayloadForJob(_taskDraftJobText);
        _showTask = true;
        await PreviewCronAsync(_taskDraftCron, debounceMs: 0);
    }

    private async Task LoadTaskConfigAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.GetApiAsync<TaskConfigDto>("api/tasks/config", CancellationToken.None);
            if (res.Success && res.Data is { } cfg)
            {
                if (cfg.DefaultTimeoutSeconds > 0) _defaultTimeoutSeconds = cfg.DefaultTimeoutSeconds;
                if (cfg.RunHistoryRetentionDays > 0) _defaultRetentionDays = cfg.RunHistoryRetentionDays;
            }
        }
        catch { /* 保持当前默认值 */ }
    }

    protected async Task OpenTaskDialogAsync(Guid id)
    {
        var task = _tasks.FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        _editingTaskId = id;
        _taskDraftName = task.Name;
        _taskDraftDescription = task.Description;
        _taskDraftJobText = task.JobName;
        _taskDraftCron = task.Cron;
        _taskDraftPayload = task.Payload;
        _taskDraftTimeoutSeconds = task.TimeoutSeconds > 0 ? task.TimeoutSeconds : 60;
        _taskDraftMaxRetries = Math.Clamp(task.MaxRetries, 0, 5);
        _taskDraftDisallowConcurrent = task.DisallowConcurrent;
        _taskDraftEnabled = task.Enabled;
        ParseWebhookPayload(_taskDraftPayload);
        _showTask = true;
        await PreviewCronAsync(_taskDraftCron, debounceMs: 0);
    }

    protected void OnJobSelected(string jobName)
    {
        _taskDraftJobText = jobName;
        if (_editingTaskId is null)
            ApplyDefaultPayloadForJob(jobName);
    }

    private void ApplyDefaultPayloadForJob(string jobName)
    {
        if (string.Equals(jobName, "purge-task-runs", StringComparison.OrdinalIgnoreCase))
        {
            _taskDraftPayload = $"{{\"retentionDays\":{_defaultRetentionDays}}}";
            ParseWebhookPayload(_taskDraftPayload);
            return;
        }
        var desc = _jobs.FirstOrDefault(j => string.Equals(j.Name, jobName, StringComparison.OrdinalIgnoreCase));
        _taskDraftPayload = desc?.DefaultPayload ?? "";
        ParseWebhookPayload(_taskDraftPayload);
    }

    private void ParseWebhookPayload(string payload)
    {
        _webhookMethod = "POST";
        _webhookUrl = "";
        _webhookBody = "";
        if (string.IsNullOrWhiteSpace(payload))
            return;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String)
                _webhookMethod = m.GetString()?.ToUpperInvariant() ?? "POST";
            if (root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String)
                _webhookUrl = u.GetString() ?? "";
            if (root.TryGetProperty("body", out var b))
                _webhookBody = b.ValueKind == JsonValueKind.String ? (b.GetString() ?? "") : b.GetRawText();
        }
        catch
        {
            // 非法 JSON 时保持默认空白，用户可重新输入
        }
    }

    private string BuildFinalPayload()
    {
        if (!IsWebhookJob)
            return _taskDraftPayload.Trim();

        return JsonSerializer.Serialize(new
        {
            url = _webhookUrl.Trim(),
            method = _webhookMethod,
            body = string.Equals(_webhookMethod, "GET", StringComparison.OrdinalIgnoreCase) ? "" : _webhookBody
        });
    }

    protected async Task ApplyCronPresetAsync(string cron)
    {
        _taskDraftCron = cron;
        await PreviewCronAsync(cron, debounceMs: 0);
    }

    protected async Task OnCronInputChangedAsync(string value)
    {
        _taskDraftCron = value ?? "";
        await PreviewCronAsync(_taskDraftCron, debounceMs: 250);
    }

    private async Task PreviewCronAsync(string cron, int debounceMs)
    {
        _cronPreviewCts?.Cancel();
        _cronPreviewCts?.Dispose();
        _cronPreviewCts = new CancellationTokenSource();
        var ct = _cronPreviewCts.Token;

        if (string.IsNullOrWhiteSpace(cron))
        {
            _cronPreview = new CronPreviewResult(false, "Cron 表达式不能为空。", []);
            return;
        }

        _previewingCron = true;
        try
        {
            if (debounceMs > 0)
                await Task.Delay(debounceMs, ct);

            var client = HttpClientFactory.CreateClient("api");
            var url = $"api/tasks/cron-preview?cron={Uri.EscapeDataString(cron.Trim())}&count=5";
            var res = await client.GetApiAsync<CronPreviewResult>(url, ct);
            if (!ct.IsCancellationRequested && res.Success && res.Data is not null)
                _cronPreview = res.Data;
        }
        catch (OperationCanceledException)
        {
            // 新输入取消旧预览
        }
        catch
        {
            // 预览失败不影响手动保存（服务端仍有强校验）
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                _previewingCron = false;
        }
    }

    protected async Task ConfirmSaveTaskAsync()
    {
        _saving = true;
        try
        {
            var payload = BuildFinalPayload();
            var client = HttpClientFactory.CreateClient("api");
            ApiResult res;
            if (_editingTaskId is { } id)
            {
                res = await client.PutApiAsync($"api/tasks/{id}", new
                {
                    name = _taskDraftName,
                    cron = _taskDraftCron,
                    description = _taskDraftDescription,
                    payload,
                    timeoutSeconds = _taskDraftTimeoutSeconds,
                    maxRetries = _taskDraftMaxRetries,
                    disallowConcurrent = _taskDraftDisallowConcurrent,
                }, CancellationToken.None);
            }
            else
            {
                res = await client.PostApiAsync("api/tasks", new
                {
                    name = _taskDraftName,
                    jobName = _taskDraftJobText,
                    cron = _taskDraftCron,
                    enabled = _taskDraftEnabled,
                    description = _taskDraftDescription,
                    payload,
                    timeoutSeconds = _taskDraftTimeoutSeconds,
                    maxRetries = _taskDraftMaxRetries,
                    disallowConcurrent = _taskDraftDisallowConcurrent,
                }, CancellationToken.None);
            }
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync(_editingTaskId is null ? "任务已创建" : "任务已更新");
            _showTask = false;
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

    protected sealed class TaskDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string JobName { get; set; } = "";
        public string Cron { get; set; } = "";
        public string Payload { get; set; } = "";
        public int TimeoutSeconds { get; set; } = 60;
        public int MaxRetries { get; set; }
        public bool DisallowConcurrent { get; set; } = true;
        public bool Enabled { get; set; }
        public DateTime? LastRunAt { get; set; }
        public DateTime? NextRunAt { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
    }

    protected sealed class TaskRunDto
    {
        public Guid Id { get; set; }
        public Guid TaskId { get; set; }
        public string TaskName { get; set; } = "";
        public int Trigger { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public int Attempt { get; set; } = 1;
        public long DurationMs { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }
    }

    protected sealed record TaskJobDescriptor(
        string Name,
        string DisplayName,
        string Description,
        string DefaultPayload);

    protected sealed record CronPreviewResult(
        bool Valid,
        string? Error,
        DateTime[] NextOccurrencesUtc);

    protected sealed record TaskConfigDto(
        int ScanIntervalSeconds,
        int DefaultTimeoutSeconds,
        int RunHistoryRetentionDays);
}
