using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BlazorBoilerplate.Abstractions;

namespace Platform.Identity.Web.Pages;

/// <summary>
/// 用户管理页交互逻辑（code-behind）。
/// 查询走标准服务端分页（PagedResult）；命令走 CQRS 管线。
/// 提示与错误统一走 IMessageService。
/// </summary>
public partial class Users
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<UserDto> DataSource = new(
        "api/users", new(["DisplayName", "Email", "IsActive", "CreatedAtUtc"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected bool Can(string perm) => _user.HasPermission(perm);

    protected UserDto[] _users = [];
    protected RoleDto[] _roles = [];
    protected List<Guid> _formRoles = [];
    protected string _search = "";
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _saving;
    protected bool _showEditor;
    protected bool _showPassword;

    protected Guid? _editingId;
    protected string _formEmail = "";
    protected string _formDisplayName = "";
    protected string _formPassword = "";
    protected bool _formActive = true;

    protected UserDto? _pwTarget;
    protected string _pwNew = "";
    protected int _passwordMinLength = 6;

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadRolesAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task RefreshAsync() => await LoadAsync();

    private async Task LoadRolesAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var paged = await client.GetPagedAsync<RoleDto>(ODataQueryUrl.Build("api/roles", 1, 500));
            _roles = [.. paged.Items];
        }
        catch { /* 角色加载失败不阻塞用户列表 */ }
    }

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            try
            {
                var cfg = await client.GetApiAsync<IdentityConfigDto>("api/users/config", CancellationToken.None);
                if (cfg.Success && cfg.Data is { PasswordMinLength: > 0 })
                    _passwordMinLength = cfg.Data.PasswordMinLength;
            }
            catch { /* 保持当前值 */ }
            var filters = string.IsNullOrWhiteSpace(_search)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_search, "Email", "DisplayName") };
            var paged = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters));
            _users = [.. paged.Items];
            _total = (int)paged.TotalCount;
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _users = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _users = [];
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

    protected async Task OnTableChangeAsync(QueryModel<UserDto> query)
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

    // ---------- 编辑弹层 ----------

    protected void OpenCreate()
    {
        _editingId = null;
        _formEmail = "";
        _formDisplayName = "";
        _formPassword = "";
        _formActive = true;
        _formRoles = [];
        _showEditor = true;
    }

    protected void OpenEdit(UserDto user)
    {
        _editingId = user.Id;
        _formEmail = user.Email;
        _formDisplayName = user.DisplayName;
        _formActive = user.IsActive;
        _formRoles = [.. user.Roles.Select(rn => _roles.FirstOrDefault(r => r.Name == rn)?.Id ?? Guid.Empty).Where(id => id != Guid.Empty)];
        _showEditor = true;
    }

    protected void CloseEditor() => _showEditor = false;

    protected void ToggleRole(Guid id, bool selected)
    {
        if (selected && !_formRoles.Contains(id))
            _formRoles.Add(id);
        else if (!selected)
            _formRoles.Remove(id);
    }

    protected async Task SaveAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = _editingId is null
                ? await client.PostApiAsync("api/users",
                    new { email = _formEmail, displayName = _formDisplayName, password = _formPassword, roles = _formRoles })
                : await client.PutApiAsync($"api/users/{_editingId}",
                    new { displayName = _formDisplayName, isActive = _formActive, roles = _formRoles });

            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }

            _ = Message.SuccessAsync(_editingId is null ? "用户已创建" : "用户已更新");
            _showEditor = false;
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

    // ---------- 重置密码 ----------

    protected void OpenResetPassword(UserDto user)
    {
        _pwTarget = user;
        _pwNew = "";
        _showPassword = true;
    }

    protected async Task SavePasswordAsync()
    {
        if (_pwTarget is null)
            return;
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.PutApiAsync($"api/users/{_pwTarget.Id}/password", new { password = _pwNew });
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            _ = Message.SuccessAsync($"密码已重置：{_pwTarget.Email}");
            _showPassword = false;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"重置失败：{ex.Message}");
        }
        finally
        {
            _saving = false;
        }
    }

    // ---------- 删除 ----------

    protected async Task ConfirmDeleteAsync(UserDto user)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.DeleteApiAsync($"api/users/{user.Id}");
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            _ = Message.SuccessAsync($"已删除：{user.Email}");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    protected sealed record IdentityConfigDto(int PasswordMinLength);

    protected sealed class UserDto
    {
        public Guid Id { get; set; }
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public bool IsActive { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public string[] Roles { get; set; } = [];
    }

    protected sealed class RoleDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public bool IsSystem { get; set; }
        public int UserCount { get; set; }
        public string[] Permissions { get; set; } = [];
    }
}
