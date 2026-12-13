using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Menus.Web.Pages;

/// <summary>
/// 菜单管理列表页交互逻辑（code-behind）。
/// 查询走标准服务端分页（PagedResult）；错误统一 Message 提示。
/// </summary>
public partial class Menus
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<MenuDto> DataSource = new(
        "api/menus", new(["Title", "SystemName", "Template", "ItemCount", "Published", "DisplayOrder", "CreatedAtUtc"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected bool Can(string perm) => _user.HasPermission(perm);

    protected List<MenuDto> _menus = [];
    protected string _search = "";
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _saving;

    // ---- 新建弹层草稿 ----
    protected bool _showCreate;
    protected string _draftTitle = "";
    protected string _draftSystemName = "";
    protected string _draftTemplate = "Navbar";
    protected bool _draftPublished = true;

    // Smartstore 菜单模板家族（预留渲染语义，当前统一数据驱动）
    protected static readonly (string Text, string Value)[] Templates =
        [("导航条（Navbar）", "Navbar"), ("列表组（ListGroup）", "ListGroup"), ("链接列表（LinkList）", "LinkList")];

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var filters = string.IsNullOrWhiteSpace(_search)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_search, "Title", "SystemName") };
            var paged = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters));
            _menus = [.. paged.Items];
            _total = (int)paged.TotalCount;
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _menus = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _menus = [];
            _total = 0;
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task OnSearchAsync()
    {
        _pageIndex = 1;
        await LoadAsync();
    }

    protected async Task OnTableChangeAsync(QueryModel<MenuDto> query)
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

    protected void GoEdit(Guid id) => Nav.NavigateTo($"/menus/{id}");

    protected async Task CreateAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.PostApiAsync("api/menus/create", new
            {
                systemName = _draftSystemName,
                title = _draftTitle,
                template = _draftTemplate,
                published = _draftPublished,
                displayOrder = 0,
            });

            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }

            _showCreate = false;
            _draftTitle = "";
            _draftSystemName = "";
            _ = Message.SuccessAsync("菜单已创建");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"创建失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }

    protected async Task DeleteAsync(MenuDto menu)
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.DeleteApiAsync($"api/menus/delete/{menu.Id}");
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            _ = Message.SuccessAsync($"菜单「{menu.Title}」已删除");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }
}
