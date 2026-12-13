using System.Net.Http.Json;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Module.Demo.Web.Pages;

/// <summary>
/// 开发示例页逻辑基类（标准前端开发参考）：
/// 演示 IHttpClientFactory("api") 双端调用、分页查询、RBAC 按钮权限判断、非阻塞 Toast 提示与多语言响应。
/// </summary>
public class DemoShowcaseBase : ComponentBase, IDisposable
{
    [Inject] protected IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IMessageService Message { get; set; } = default!;
    [Inject] protected ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<DemoItemVm> DataSource = new(
        "api/demo/items", new(["Code", "Title", "Category", "Priority", "IsEnabled", "ModifiedAtUtc"]));

    protected ClaimsPrincipal _user = new(new ClaimsIdentity());
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected DemoItemVm[] _items = [];
    protected DemoStatsVm? _stats;
    protected int _total;
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected string? _keyword;
    protected string? _category;
    protected string _statusFilter = "all";
    protected bool _loading;
    protected bool _saving;
    protected bool _pinging;
    protected bool _modalOpen;
    protected Guid? _editingId;
    protected DemoFormModel _form = new();

    protected sealed record DemoItemVm(
        Guid Id,
        string Code,
        string Title,
        string Category,
        string Description,
        int Priority,
        bool IsEnabled,
        string CreatedBy,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset ModifiedAtUtc);

    protected sealed record DemoStatsVm(int Total, int Enabled, int Disabled, int Categories, string[] CategoryList, int EventCount, string? LastEvent, bool CsvExportEnabled = true);

    protected sealed class DemoFormModel
    {
        public string Code { get; set; } = "";
        public string Title { get; set; } = "";
        public string Category { get; set; } = "业务示例";
        public string Description { get; set; } = "";
        public int Priority { get; set; } = 50;
        public bool IsEnabled { get; set; } = true;
    }

    protected bool Can(string permission) =>
        _user.Identity?.IsAuthenticated == true &&
        (_user.IsInRole("Admin") || _user.HasClaim("perm", permission));

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadStatsAsync();
    }

    protected async Task ReloadAllAsync()
    {
        await Task.WhenAll(LoadItemsAsync(), LoadStatsAsync());
    }

    protected async Task LoadItemsAsync()
    {
        _loading = true;
        try
        {
            var filters = new List<string>();
            if (!string.IsNullOrWhiteSpace(_keyword))
                filters.Add(ODataQueryUrl.ContainsAny(_keyword, "Code", "Title", "Description"));
            if (!string.IsNullOrWhiteSpace(_category))
                filters.Add($"Category eq {ODataQueryUrl.Quote(_category)}");
            if (_statusFilter == "enabled") filters.Add("IsEnabled eq true");
            else if (_statusFilter == "disabled") filters.Add("IsEnabled eq false");

            var http = HttpClientFactory.CreateClient("api");
            var page = await DataSource.LoadAsync(http, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters));
            _items = [.. page.Items];
            _total = (int)page.TotalCount;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载示例列表失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task LoadStatsAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _stats = await http.GetDataAsync<DemoStatsVm>("api/demo/stats");
        }
        catch { /* 忽略统计加载异常 */ }
    }

    protected async Task OnSearchAsync()
    {
        _pageIndex = 1;
        await LoadItemsAsync();
    }

    protected async Task OnTableChangeAsync(QueryModel<DemoItemVm> query)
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
        await LoadItemsAsync();
    }

    protected void OpenCreate()
    {
        _editingId = null;
        _form = new DemoFormModel();
        _modalOpen = true;
    }

    protected void OpenEdit(DemoItemVm item)
    {
        _editingId = item.Id;
        _form = new DemoFormModel
        {
            Code = item.Code,
            Title = item.Title,
            Category = item.Category,
            Description = item.Description,
            Priority = item.Priority,
            IsEnabled = item.IsEnabled
        };
        _modalOpen = true;
    }

    protected async Task SaveModalAsync()
    {
        if (string.IsNullOrWhiteSpace(_form.Code) || string.IsNullOrWhiteSpace(_form.Title))
        {
            _ = Message.WarningAsync("编码和标题不能为空");
            return;
        }

        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            ApiResult res;
            if (_editingId is null)
            {
                res = await http.PostApiAsync("api/demo/items", new
                {
                    code = _form.Code,
                    title = _form.Title,
                    category = _form.Category,
                    description = _form.Description,
                    priority = _form.Priority,
                    isEnabled = _form.IsEnabled
                });
            }
            else
            {
                res = await http.PutApiAsync($"api/demo/items/{_editingId}", new
                {
                    title = _form.Title,
                    category = _form.Category,
                    description = _form.Description,
                    priority = _form.Priority,
                    isEnabled = _form.IsEnabled
                });
            }

            if (res.Success)
            {
                _modalOpen = false;
                _ = Message.SuccessAsync(_editingId is null ? "新增示例成功" : "更新示例成功");
                await ReloadAllAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"保存失败：{res.Message}");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    protected async Task ToggleStatusAsync(DemoItemVm item, bool enabled)
    {
        var http = HttpClientFactory.CreateClient("api");
        using var resp = await http.PatchAsJsonAsync(
            $"api/demo/items/{item.Id}/status",
            new { isEnabled = enabled },
            ApiHttpClientExtensions.WebJsonOptions);
        if (resp.IsSuccessStatusCode)
        {
            _ = Message.SuccessAsync(enabled ? $"已启用：{item.Title}" : $"已停用：{item.Title}");
            await ReloadAllAsync();
        }
        else
        {
            _ = Message.ErrorAsync($"状态切换失败：{await resp.ReadApiErrorAsync()}");
        }
    }

    protected async Task DeleteAsync(DemoItemVm item)
    {
        var http = HttpClientFactory.CreateClient("api");
        var res = await http.DeleteApiAsync($"api/demo/items/{item.Id}");
        if (res.Success)
        {
            _ = Message.SuccessAsync($"已删除：{item.Title}");
            await ReloadAllAsync();
        }
        else
        {
            _ = Message.ErrorAsync($"删除失败：{res.Message}");
        }
    }

    protected async Task PingBusAsync()
    {
        _pinging = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var res = await http.PostApiAsync("api/demo/ping-bus");
            if (res.Success)
            {
                _ = Message.SuccessAsync(string.IsNullOrWhiteSpace(res.Message)
                    ? "已发布 ChannelBus 演示事件（sf:demo/item-changed）"
                    : res.Message);
                await LoadStatsAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"触发失败：{res.Message}");
            }
        }
        finally
        {
            _pinging = false;
        }
    }

    protected void ExportCsv() => Nav.NavigateTo("/api/demo/export", forceLoad: true);

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;
}

