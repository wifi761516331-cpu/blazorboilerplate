using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Auditing.Web.Pages;

/// <summary>
/// 审计日志页交互逻辑（code-behind）。
/// BB 双端范式：服务端分页查询（GetPagedAsync），渲染模式无关；
/// 提示与错误统一走 AntDesign IMessageService。
/// </summary>
public partial class ActivityLogs
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<AuditLogDto> DataSource = new(
        "api/audit/logs", new(["Action", "Entity", "Actor", "Detail", "Ip", "CreatedAtUtc"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected List<AuditLogDto> _logs = [];
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;
    protected string _search = "";
    protected string _actionFilter = "";
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _clearing;
    protected bool _showClear;
    protected int _retainDays = 90;
    protected bool _showDetail;
    protected AuditLogDto? _detailLog;

    protected List<ActionFilterOption> _actionFilterItems = [];
    // 常用操作类型集合
    private static readonly string[] KnownActions = ["System", "Login", "Logout", "Create", "Update", "Delete", "Export", "Import"];

    protected bool Can(string perm) => _user.HasPermission(perm);

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        _actionFilterItems = [new("全部操作类型", "")];
        _actionFilterItems.AddRange(KnownActions.Select(a => new ActionFilterOption(a, a)));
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
                filters.Add(ODataQueryUrl.ContainsAny(_search, "Actor", "Detail", "Entity"));
            if (!string.IsNullOrWhiteSpace(_actionFilter))
                filters.Add($"Action eq {ODataQueryUrl.Quote(_actionFilter)}");

            var page = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters), CancellationToken.None);
            _logs = [.. page.Items];
            _total = (int)page.TotalCount;
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _logs = [];
            _total = 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _logs = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _logs = [];
            _total = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task OnTableChangeAsync(QueryModel<AuditLogDto> query)
    {
        _pageIndex = query.PageIndex;
        _pageSize = query.PageSize;
        _sorts = query.SortModel
            .Where(s => s.SortDirection != SortDirection.None && !string.IsNullOrWhiteSpace(s.FieldName))
            .OrderBy(s => s.Priority)
            .Select(s => new ODataSort(s.FieldName, s.SortDirection == SortDirection.Descending))
            .ToList();
        _columnFilters = query.FilterModel
            .Where(fm => !string.IsNullOrWhiteSpace(fm.FieldName))
            .SelectMany(fm => fm.Filters.Select(f => new ODataColumnFilter(
                fm.FieldName, f.FilterCompareOperator.ToString(), f.Value, f.FilterCondition == TableFilterCondition.Or)))
            .ToList();
        await LoadAsync();
    }

    protected async Task OnSearchAsync()
    {
        _search ??= "";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnActionFilterChanged(ActionFilterOption? selected)
    {
        _actionFilter = selected?.Value ?? "";
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task ConfirmClearAsync()
    {
        _clearing = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var res = await client.DeleteApiAsync($"api/audit/logs?days={_retainDays}", CancellationToken.None);
            if (!res.Success)
            {
                _ = Message.ErrorAsync(res.Message);
                return;
            }
            _ = Message.SuccessAsync($"已清理 {_retainDays} 天前的审计日志");
            _showClear = false;
            _pageIndex = 1;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"清理失败：{ex.Message}");
        }
        finally
        {
            _clearing = false;
        }
    }

    /// <summary>打开行详情抽屉。</summary>
    protected void ShowDetail(AuditLogDto log)
    {
        _detailLog = log;
        _showDetail = true;
    }

    /// <summary>操作类型标签配色（读绿 / 写蓝 / 改橙 / 删红 / 系统灰）。</summary>
    protected static TagColor ActionTagColor(string action) => action switch
    {
        "Login" => TagColor.Green,
        "Logout" => TagColor.Default,
        "Create" => TagColor.Blue,
        "Update" => TagColor.Orange,
        "Delete" => TagColor.Red,
        _ => TagColor.Default,
    };

    protected static string Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : value[..max] + "…";

    protected sealed record ActionFilterOption(string Label, string Value);

    protected sealed class AuditLogDto
    {
        public Guid Id { get; set; }
        public string Action { get; set; } = "";
        public string Entity { get; set; } = "";
        public string? EntityId { get; set; }
        public string Actor { get; set; } = "";
        public string? Ip { get; set; }
        public string Detail { get; set; } = "";
        public DateTimeOffset CreatedAtUtc { get; set; }
        public string? Method { get; set; }
        public int? StatusCode { get; set; }
        public long? ElapsedMs { get; set; }
        public string? UserAgent { get; set; }
        public string? QueryString { get; set; }
        public string? RequestBody { get; set; }
    }
}
