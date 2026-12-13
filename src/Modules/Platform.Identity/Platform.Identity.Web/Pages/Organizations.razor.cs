using System.Security.Claims;
using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using BlazorBoilerplate.Abstractions;

namespace Platform.Identity.Web.Pages;

public class OrganizationsBase : ComponentBase, IDisposable
{
    [Inject] protected IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] protected IMessageService Message { get; set; } = default!;
    [Inject] protected ILocalizationService L { get; set; } = default!;

    protected ClaimsPrincipal _user = new(new ClaimsIdentity());
    protected List<OrgVm> _orgs = [];
    protected List<OrgTreeRow> _flatTree = [];
    protected OrgVm? _selectedOrg;
    protected List<OrgMemberVm> _members = [];
    protected List<UserLookupVm> _userLookup = [];
    protected bool _loading = true;
    protected bool _loadingMembers;
    protected bool _loadingPermissions;
    protected bool _saving;
    protected bool _savingPermissions;
    protected string _activeTab = "members";

    protected string[] _permGroups = [];
    protected PermissionItem[] _permItems = [];
    protected List<PermNode> _permTree = [];
    protected HashSet<string> _orgPermissions = new(StringComparer.OrdinalIgnoreCase);

    protected bool _orgModalOpen;
    protected Guid? _editingOrgId;
    protected OrgFormModel _orgForm = new();

    protected bool _memberModalOpen;
    protected bool _editingMember;
    protected MemberFormModel _memberForm = new();

    protected sealed record OrgVm(Guid Id, Guid? ParentId, string Code, string Name, string Description, int SortOrder, DateTimeOffset CreatedAtUtc, int MemberCount, int PermissionCount = 0);
    protected sealed record OrgTreeRow(OrgVm Org, int Depth);
    protected sealed record OrgMemberVm(Guid UserId, string Email, string DisplayName, bool IsActive, Guid OrganizationId, string OrganizationName, string Position, bool IsPrimary, DateTime JoinedAtUtc);
    protected sealed record UserLookupVm(Guid Id, string Email, string DisplayName, bool IsActive);

    protected sealed class PermissionItem
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
    }

    protected sealed class PermissionCatalog
    {
        public string[] Groups { get; set; } = [];
        public PermissionItem[] Items { get; set; } = [];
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

    protected sealed class OrgFormModel
    {
        public Guid? ParentId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int SortOrder { get; set; }
    }

    protected sealed class MemberFormModel
    {
        public Guid? UserId { get; set; }
        public string Position { get; set; } = "";
        public bool IsPrimary { get; set; }
    }

    protected bool Can(string perm) =>
        _user.Identity?.IsAuthenticated == true &&
        (_user.IsInRole("Administrators") || _user.HasClaim("perm", "*") || _user.HasClaim("perm", perm));

    protected override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadPermissionCatalogAsync();
        await LoadOrgsAsync();
    }

    private async Task LoadPermissionCatalogAsync()
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var catalog = await http.GetDataAsync<PermissionCatalog>("api/permissions");
            _permGroups = catalog?.Groups ?? [];
            _permItems = catalog?.Items ?? [];

            try
            {
                var items = await http.GetDataAsync<SidebarItem[]>("api/menus/sidebar/admin-sidebar?includeButtons=true") ?? [];
                _permTree = BuildPermTree(items);
            }
            catch { _permTree = []; }
        }
        catch { /* 权限目录加载失败不阻塞组织树 */ }
    }

    private List<PermNode> BuildPermTree(SidebarItem[] items)
    {
        var permName = _permItems.ToDictionary(p => p.Key, p => p.Name, StringComparer.OrdinalIgnoreCase);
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

        var covered = roots.SelectMany(FlattenPerm).Select(n => n.Permission).Where(p => p is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = _permItems.Where(p => !covered.Contains(p.Key)).ToList();
        if (others.Count > 0 && roots.Count > 0)
        {
            var group = new PermNode { Kind = 0, Title = L.T("identity.roles.otherPermissions", "其他权限"), Icon = "appstore" };
            foreach (var p in others)
                group.Children.Add(new PermNode { Kind = 2, Title = p.Name, Permission = p.Key });
            roots.Add(group);
        }
        return roots;
    }

    private static IEnumerable<PermNode> FlattenPerm(PermNode n) =>
        new[] { n }.Concat(n.Children.SelectMany(FlattenPerm));

    protected int NodeState(PermNode n)
    {
        var keys = FlattenPerm(n).Select(x => x.Permission).Where(p => p is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (keys.Count == 0) return 0;
        var selected = keys.Count(_orgPermissions.Contains);
        return selected == 0 ? 0 : selected == keys.Count ? 2 : 1;
    }

    protected void TogglePermNode(PermNode n, bool selected)
    {
        foreach (var key in FlattenPerm(n).Select(x => x.Permission).Where(p => p is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            ToggleOrgPermission(key, selected);
    }

    protected void ExpandAllPerms(bool expanded)
    {
        foreach (var node in _permTree.SelectMany(FlattenPerm))
            node.Expanded = expanded;
    }

    protected void SelectAllPerms(bool selected)
    {
        foreach (var root in _permTree)
            TogglePermNode(root, selected);
    }

    protected IEnumerable<PermissionItem> GroupPermissions(string group) =>
        _permItems.Where(p => p.Group == group);

    protected void ToggleOrgPermission(string key, bool selected)
    {
        if (selected) _orgPermissions.Add(key);
        else _orgPermissions.Remove(key);
    }

    protected void TogglePermGroup(string group)
    {
        var keys = GroupPermissions(group).Select(p => p.Key).ToList();
        var allSelected = keys.All(_orgPermissions.Contains);
        if (allSelected)
            foreach (var k in keys) _orgPermissions.Remove(k);
        else
            foreach (var k in keys) _orgPermissions.Add(k);
    }

    protected async Task LoadOrgsAsync()
    {
        _loading = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _orgs = await http.GetDataAsync<List<OrgVm>>("api/organizations") ?? [];
            _flatTree = BuildFlatTree(_orgs);

            if (_selectedOrg is not null)
                _selectedOrg = _orgs.FirstOrDefault(o => o.Id == _selectedOrg.Id);
            _selectedOrg ??= _flatTree.FirstOrDefault()?.Org;

            if (_selectedOrg is not null)
            {
                await LoadMembersAsync(_selectedOrg.Id);
                await LoadOrgPermissionsAsync(_selectedOrg.Id);
            }
            else
            {
                _members = [];
                _orgPermissions.Clear();
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载组织机构失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
        }
    }

    protected async Task SelectOrgAsync(OrgVm org)
    {
        _selectedOrg = org;
        await LoadMembersAsync(org.Id);
        await LoadOrgPermissionsAsync(org.Id);
    }

    private async Task LoadOrgPermissionsAsync(Guid orgId)
    {
        _loadingPermissions = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var perms = await http.GetDataAsync<string[]>($"api/organizations/{orgId}/permissions") ?? [];
            _orgPermissions = new HashSet<string>(perms, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _orgPermissions.Clear();
            _ = Message.ErrorAsync($"加载组织权限失败：{ex.Message}");
        }
        finally
        {
            _loadingPermissions = false;
        }
    }

    protected async Task SavePermissionsAsync()
    {
        if (_selectedOrg is null) return;
        _savingPermissions = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var result = await http.PutApiAsync($"api/organizations/{_selectedOrg.Id}/permissions", new
            {
                permissions = _orgPermissions.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
            });
            if (result.Success)
            {
                _ = Message.SuccessAsync(L.T("identity.organizations.permissionsSaved", "组织权限已保存"));
                await LoadOrgsAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"保存组织权限失败：{result.Message}");
            }
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"保存组织权限失败：{ex.Message}");
        }
        finally
        {
            _savingPermissions = false;
        }
    }

    private async Task LoadMembersAsync(Guid orgId)
    {
        _loadingMembers = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _members = await http.GetDataAsync<List<OrgMemberVm>>($"api/organizations/{orgId}/members") ?? [];
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载成员失败：{ex.Message}");
        }
        finally
        {
            _loadingMembers = false;
        }
    }

    protected void OpenCreateOrg(Guid? parentId)
    {
        _editingOrgId = null;
        _orgForm = new OrgFormModel { ParentId = parentId };
        _orgModalOpen = true;
    }

    protected void OpenEditOrg(OrgVm org)
    {
        _editingOrgId = org.Id;
        _orgForm = new OrgFormModel
        {
            ParentId = org.ParentId,
            Code = org.Code,
            Name = org.Name,
            Description = org.Description,
            SortOrder = org.SortOrder
        };
        _orgModalOpen = true;
    }

    protected async Task SaveOrgAsync()
    {
        if (string.IsNullOrWhiteSpace(_orgForm.Code) || string.IsNullOrWhiteSpace(_orgForm.Name))
        {
            _ = Message.WarningAsync("组织编码和名称不能为空");
            return;
        }
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var result = _editingOrgId is null
                ? await http.PostApiAsync("api/organizations", new
                {
                    parentId = _orgForm.ParentId,
                    code = _orgForm.Code,
                    name = _orgForm.Name,
                    description = _orgForm.Description,
                    sortOrder = _orgForm.SortOrder
                })
                : await http.PutApiAsync($"api/organizations/{_editingOrgId}", new
                {
                    parentId = _orgForm.ParentId,
                    name = _orgForm.Name,
                    description = _orgForm.Description,
                    sortOrder = _orgForm.SortOrder
                });

            if (result.Success)
            {
                _orgModalOpen = false;
                _ = Message.SuccessAsync(_editingOrgId is null ? "组织已创建" : "组织已更新");
                await LoadOrgsAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"保存失败：{result.Message}");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    protected async Task DeleteOrgAsync(OrgVm org)
    {
        var http = HttpClientFactory.CreateClient("api");
        var result = await http.DeleteApiAsync($"api/organizations/{org.Id}");
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已删除组织：{org.Name}");
            if (_selectedOrg?.Id == org.Id) _selectedOrg = null;
            await LoadOrgsAsync();
        }
        else
        {
            _ = Message.ErrorAsync($"删除失败：{result.Message}");
        }
    }

    protected async Task OpenAddMemberAsync()
    {
        await EnsureUsersLookupAsync();
        _editingMember = false;
        _memberForm = new MemberFormModel();
        _memberModalOpen = true;
    }

    protected async Task OpenEditMember(OrgMemberVm m)
    {
        await EnsureUsersLookupAsync();
        _editingMember = true;
        _memberForm = new MemberFormModel
        {
            UserId = m.UserId,
            Position = m.Position,
            IsPrimary = m.IsPrimary
        };
        _memberModalOpen = true;
    }

    private async Task EnsureUsersLookupAsync()
    {
        if (_userLookup.Count > 0) return;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            _userLookup = await http.GetDataAsync<List<UserLookupVm>>("api/organizations/users-lookup") ?? [];
        }
        catch { }
    }

    protected async Task SaveMemberAsync()
    {
        if (_selectedOrg is null || !_memberForm.UserId.HasValue)
        {
            _ = Message.WarningAsync("请选择用户");
            return;
        }
        _saving = true;
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var result = await http.PostApiAsync($"api/organizations/{_selectedOrg.Id}/members", new
            {
                userId = _memberForm.UserId.Value,
                position = _memberForm.Position,
                isPrimary = _memberForm.IsPrimary
            });
            if (result.Success)
            {
                _memberModalOpen = false;
                _ = Message.SuccessAsync(_editingMember ? "已更新成员岗位与主组织" : "已添加成员");
                await LoadOrgsAsync();
            }
            else
            {
                _ = Message.ErrorAsync($"操作失败：{result.Message}");
            }
        }
        finally
        {
            _saving = false;
        }
    }

    protected async Task RemoveMemberAsync(OrgMemberVm m)
    {
        if (_selectedOrg is null) return;
        var http = HttpClientFactory.CreateClient("api");
        var result = await http.DeleteApiAsync($"api/organizations/{_selectedOrg.Id}/members/{m.UserId}");
        if (result.Success)
        {
            _ = Message.SuccessAsync($"已移出成员：{m.DisplayName}");
            await LoadOrgsAsync();
        }
        else
        {
            _ = Message.ErrorAsync($"移除失败：{result.Message}");
        }
    }

    private static List<OrgTreeRow> BuildFlatTree(List<OrgVm> orgs)
    {
        var result = new List<OrgTreeRow>();
        var byParent = orgs.GroupBy(o => o.ParentId ?? Guid.Empty)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToList());
        var visited = new HashSet<Guid>();

        void Walk(Guid parentKey, int depth)
        {
            if (!byParent.TryGetValue(parentKey, out var children)) return;
            foreach (var c in children)
            {
                if (!visited.Add(c.Id)) continue;
                result.Add(new OrgTreeRow(c, depth));
                Walk(c.Id, depth + 1);
            }
        }

        Walk(Guid.Empty, 0);
        foreach (var orphan in orgs.Where(o => !visited.Contains(o.Id)))
            result.Add(new OrgTreeRow(orphan, 0));

        return result;
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    protected RenderFragment RenderPermNode(PermNode n) => builder =>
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
        builder.AddAttribute(16, "Disabled", !Can("Identity.Organizations.AssignPermissions"));
        builder.AddAttribute(17, "CheckedChanged", EventCallback.Factory.Create<bool>(this, (bool v) => TogglePermNode(n, v)));
        builder.CloseComponent();

        builder.OpenElement(18, "span");
        builder.AddAttribute(19, "class", "perm-tree-label");
        if (!string.IsNullOrWhiteSpace(n.Icon))
        {
            builder.OpenComponent<Icon>(20);
            builder.AddAttribute(21, "Type", n.Icon);
            builder.AddAttribute(22, "Theme", IconThemeType.Outline);
            builder.CloseComponent();
        }
        builder.OpenElement(23, "span");
        builder.AddAttribute(24, "class", "perm-tree-title");
        builder.AddContent(25, n.Title);
        builder.CloseElement();
        builder.CloseElement();

        builder.CloseElement();

        if (n.Expanded && n.Children.Count > 0)
        {
            builder.OpenElement(26, "div");
            builder.AddAttribute(27, "class", "perm-tree-children");
            foreach (var child in n.Children)
                builder.AddContent(28, RenderPermNode(child));
            builder.CloseElement();
        }

        builder.CloseElement();
    };
}

