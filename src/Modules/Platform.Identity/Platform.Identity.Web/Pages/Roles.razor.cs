using System.Net;
using System.Security.Claims;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using BlazorBoilerplate.Abstractions;

namespace Platform.Identity.Web.Pages;

/// <summary>
/// 角色管理页交互逻辑（code-behind）。
/// 提示与错误统一走 IMessageService。
/// </summary>
public partial class Roles
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private static readonly ODataTableSource<RoleDto> DataSource = new(
        "api/roles", new(["Name", "Description", "UserCount", "IsSystem"]));

    private ClaimsPrincipal? _user;
    private List<ODataSort> _sorts = [];
    private List<ODataColumnFilter> _columnFilters = [];
    protected bool Can(string perm) => _user.HasPermission(perm);

    protected RoleDto[] _roles = [];
    protected List<string> _formPermissions = [];
    protected string _search = "";
    protected int _pageIndex = 1;
    protected int _pageSize = 10;
    protected int _total;
    protected string[] _groups = [];
    protected PermissionItem[] _permissions = [];
    protected List<PermNode> _tree = [];
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _saving;
    protected bool _showEditor;
    protected bool _editingIsSystem;

    protected Guid? _editingId;
    protected string _formName = "";
    protected string _formDescription = "";

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadPermissionsAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected async Task RefreshAsync() => await LoadAsync();

    private async Task LoadPermissionsAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var catalog = await client.GetDataAsync<PermissionCatalog>("api/permissions");
            _groups = catalog?.Groups ?? [];
            _permissions = catalog?.Items ?? [];

            // 与菜单管理一致：按 admin-sidebar 的「分组 → 菜单 → 按钮权限」构建授权树（菜单模块未加载时回退到分组矩阵）
            try
            {
                var items = await client.GetDataAsync<SidebarItem[]>("api/menus/sidebar/admin-sidebar?includeButtons=true") ?? [];
                _tree = BuildTree(items);
            }
            catch { _tree = []; }
        }
        catch { /* 权限目录加载失败不阻塞列表 */ }
    }

    private List<PermNode> BuildTree(SidebarItem[] items)
    {
        var permName = _permissions.ToDictionary(p => p.Key, p => p.Name, StringComparer.OrdinalIgnoreCase);
        var byParent = items.Where(i => i.ParentItemId is not null)
            .GroupBy(i => i.ParentItemId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.DisplayOrder).ToList());

        PermNode? Build(SidebarItem item)
        {
            var kind = item.LinkType == 2 ? 0 : item.LinkType == 3 ? 2 : 1;
            var node = new PermNode
            {
                Kind = kind,
                Expanded = kind == 0,
                Permission = string.IsNullOrWhiteSpace(item.Permission) ? null : item.Permission,
                Icon = kind == 2 ? "" : item.Icon ?? "",
                Title = kind == 2 && item.Permission is { Length: > 0 } p && permName.TryGetValue(p, out var n) ? n : item.Title
            };
            if (byParent.TryGetValue(item.Id, out var kids))
                foreach (var k in kids)
                    if (Build(k) is { } child) node.Children.Add(child);
            return node.Permission is null && node.Children.Count == 0 ? null : node;
        }

        var roots = new List<PermNode>();
        foreach (var r in items.Where(i => i.ParentItemId is null).OrderBy(i => i.DisplayOrder))
            if (Build(r) is { } node) roots.Add(node);

        // 未挂在任何菜单下的权限（如平台级开关）归入「其他权限」
        var covered = roots.SelectMany(Flatten).Select(n => n.Permission).Where(p => p is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = _permissions.Where(p => !covered.Contains(p.Key)).ToList();
        if (others.Count > 0 && roots.Count > 0)
        {
            var group = new PermNode { Kind = 0, Title = L.T("identity.roles.otherPermissions", "其他权限"), Icon = "appstore" };
            foreach (var p in others)
                group.Children.Add(new PermNode { Kind = 2, Title = p.Name, Permission = p.Key });
            roots.Add(group);
        }
        return roots;
    }

    private static IEnumerable<PermNode> Flatten(PermNode n) =>
        new[] { n }.Concat(n.Children.SelectMany(Flatten));

    /// <summary>0 = 未选，1 = 部分选中，2 = 全选（含本节点及所有后代权限）。</summary>
    protected int NodeState(PermNode n)
    {
        var keys = Flatten(n).Select(x => x.Permission).Where(p => p is not null).Cast<string>().Distinct().ToList();
        if (keys.Count == 0) return 0;
        var selected = keys.Count(_formPermissions.Contains);
        return selected == 0 ? 0 : selected == keys.Count ? 2 : 1;
    }

    protected void ToggleNode(PermNode n, bool selected)
    {
        foreach (var key in Flatten(n).Select(x => x.Permission).Where(p => p is not null).Cast<string>().Distinct())
            TogglePermission(key, selected);
    }

    protected sealed class PermNode
    {
        public string Title { get; set; } = "";
        public string? Permission { get; set; }
        public string Icon { get; set; } = "";
        public int Kind { get; set; }
        public bool Expanded { get; set; } = true;
        public List<PermNode> Children { get; } = [];
    }

    private sealed class SidebarItem
    {
        public Guid Id { get; set; }
        public Guid? ParentItemId { get; set; }
        public string Title { get; set; } = "";
        public int LinkType { get; set; }
        public string? Icon { get; set; }
        public string? Permission { get; set; }
        public int DisplayOrder { get; set; }
    }

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var filters = string.IsNullOrWhiteSpace(_search)
                ? null
                : new[] { ODataQueryUrl.ContainsAny(_search, "Name", "Description") };
            var paged = await DataSource.LoadAsync(client, new(_pageIndex, _pageSize, _sorts, filters, _columnFilters));
            _roles = [.. paged.Items];
            _total = (int)paged.TotalCount;
        }
        catch (ApiRequestException ex) when (ex.StatusCode == HttpStatusCode.Locked)
        {
            _fatalError = "系统尚未安装，请先完成安装向导。";
            _roles = [];
            _total = 0;
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _roles = [];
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

    protected async Task OnTableChangeAsync(QueryModel<RoleDto> query)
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

    protected IEnumerable<PermissionItem> GroupPermissions(string group) =>
        _permissions.Where(p => p.Group == group);

    // ---------- 编辑弹层 ----------

    protected void OpenCreate()
    {
        _editingId = null;
        _editingIsSystem = false;
        _formName = "";
        _formDescription = "";
        _formPermissions = [];
        _showEditor = true;
    }

    protected void OpenEdit(RoleDto role)
    {
        _editingId = role.Id;
        _editingIsSystem = role.IsSystem;
        _formName = role.Name;
        _formDescription = role.Description;
        _formPermissions = [.. role.Permissions];
        _showEditor = true;
    }

    protected void TogglePermission(string key, bool selected)
    {
        if (selected && !_formPermissions.Contains(key))
            _formPermissions.Add(key);
        else if (!selected)
            _formPermissions.Remove(key);
    }

    protected void ToggleGroup(string group)
    {
        var keys = GroupPermissions(group).Select(p => p.Key).ToList();
        var allSelected = keys.All(_formPermissions.Contains);
        if (allSelected)
            _formPermissions.RemoveAll(keys.Contains);
        else
            _formPermissions.AddRange(keys.Where(k => !_formPermissions.Contains(k)));
    }

    protected async Task SaveAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var payload = new { name = _formName, description = _formDescription, permissions = _formPermissions };
            var result = _editingId is null
                ? await client.PostApiAsync("api/roles", payload)
                : await client.PutApiAsync($"api/roles/{_editingId}", payload);

            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }

            _ = Message.SuccessAsync(_editingId is null ? "角色已创建" : "角色已更新");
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

    // ---------- 删除 ----------

    protected async Task ConfirmDeleteAsync(RoleDto role)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.DeleteApiAsync($"api/roles/{role.Id}");
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            _ = Message.SuccessAsync($"已删除角色：{role.Name}");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"删除失败：{ex.Message}");
        }
    }

    protected sealed class PermissionItem
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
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

    protected sealed class PermissionCatalog
    {
        public string[] Groups { get; set; } = [];
        public PermissionItem[] Items { get; set; } = [];
    }

    protected RenderFragment RenderNode(PermNode n) => builder =>
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "class", "perm-tree-node");

        builder.OpenElement(2, "div");
        builder.AddAttribute(3, "class", "perm-tree-row " + (n.Kind == 0 ? "header" : ""));

        if (n.Children.Count > 0)
        {
            builder.OpenElement(4, "button");
            builder.AddAttribute(5, "type", "button");
            builder.AddAttribute(6, "class", "perm-tree-toggle");
            builder.AddAttribute(7, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, () => n.Expanded = !n.Expanded));
            builder.OpenComponent<Icon>(8);
            builder.AddAttribute(9, "Type", n.Expanded ? "down" : "right");
            builder.AddAttribute(10, "Theme", IconThemeType.Outline);
            builder.CloseComponent();
            builder.CloseElement();
        }
        else
        {
            builder.OpenElement(11, "span");
            builder.AddAttribute(12, "class", "perm-tree-toggle spacer");
            builder.CloseElement();
        }

        builder.OpenComponent<Checkbox>(13);
        builder.AddAttribute(14, "Checked", NodeState(n) == 2);
        builder.AddAttribute(15, "Indeterminate", NodeState(n) == 1);
        builder.AddAttribute(16, "CheckedChanged", EventCallback.Factory.Create<bool>(this, (bool v) => ToggleNode(n, v)));
        builder.CloseComponent();

        builder.OpenElement(17, "span");
        builder.AddAttribute(18, "class", "perm-tree-label");
        if (!string.IsNullOrWhiteSpace(n.Icon))
        {
            builder.OpenComponent<Icon>(19);
            builder.AddAttribute(20, "Type", n.Icon);
            builder.AddAttribute(21, "Theme", IconThemeType.Outline);
            builder.CloseComponent();
        }
        builder.OpenElement(22, "span");
        builder.AddAttribute(23, "class", "perm-tree-title");
        builder.AddContent(24, n.Title);
        builder.CloseElement();
        builder.CloseElement();

        builder.CloseElement();

        if (n.Expanded && n.Children.Count > 0)
        {
            builder.OpenElement(25, "div");
            builder.AddAttribute(26, "class", "perm-tree-children");
            foreach (var child in n.Children)
                builder.AddContent(27, RenderNode(child));
            builder.CloseElement();
        }

        builder.CloseElement();
    };
}
