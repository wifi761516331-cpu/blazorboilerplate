using System.Reflection;
using System.Security.Claims;
using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using BlazorBoilerplate.Abstractions;

namespace Platform.Menus.Web.Pages;

/// <summary>
/// 菜单编辑页交互逻辑（Smartstore Edit 范式）：
/// 菜单信息表单 + 菜单项树（左树右表单、同级上下移、子树级联删除）。
/// </summary>
public partial class MenuEdit
{
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;

    private ClaimsPrincipal? _user;
    protected bool Can(string perm) => _user.HasPermission(perm);

    [Parameter] public Guid Id { get; set; }

    protected MenuDto? _menu;
    protected List<MenuItemDto> _items = [];
    protected string? _fatalError;
    protected bool _loading = true;
    protected bool _saving;

    // ---- 菜单表单草稿 ----
    protected string _menuTitle = "";
    protected string _menuTemplate = "Navbar";
    protected int _menuDisplayOrder;
    protected bool _menuPublished = true;

    // ---- 菜单项树 ----
    protected HashSet<Guid> _expanded = [];
    protected List<MenuItemDto> _rootNodes = [];

    // ---- 菜单项编辑 ----
    protected enum ItemMode { None, Edit, Create }
    protected ItemMode _itemMode = ItemMode.None;
    protected Guid? _editingItemId;
    protected Guid? _draftParentId;
    protected string _draftItemTitle = "";
    protected int _draftLinkType;
    protected string _draftLinkTarget = "";
    protected string _draftIcon = "";
    protected string _draftPermission = "";
    protected int _draftItemOrder;
    protected bool _draftItemPublished = true;
    protected bool _draftItemExpanded;

    // ---- 权限目录（api/permissions）----
    protected sealed record PermissionOption(string Key, string Label, string Group);
    protected sealed class PermissionCatalogDto
    {
        public string[] Groups { get; set; } = [];
        public PermissionItemDto[] Items { get; set; } = [];
    }
    protected sealed class PermissionItemDto
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Group { get; set; } = "";
    }
    protected List<PermissionOption> _permissionOptions = [];

    // ---- 全量 Ant Design 可视化图标选择器（反射 IconType.Outline 全量常量 + 分类 + 分页） ----
    protected sealed record IconOption(string Value, string Label, string Category);
    protected bool _showIconPicker;
    protected string _iconSearch = "";
    protected string _iconCategory = "common";
    protected int _iconPage = 1;
    protected const int IconPageSize = 48;

    private static readonly Dictionary<string, string> CommonIconLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dashboard"] = "仪表盘",
        ["home"] = "首页",
        ["appstore"] = "模块 / 应用",
        ["user"] = "用户",
        ["team"] = "团队 / 组织",
        ["safety-certificate"] = "角色 / 安全",
        ["lock"] = "权限 / 锁定",
        ["unlock"] = "解锁",
        ["key"] = "密钥 / 按钮权限",
        ["menu"] = "菜单",
        ["bars"] = "列表",
        ["setting"] = "系统设置",
        ["control"] = "控制台",
        ["audit"] = "审计日志",
        ["file-text"] = "文档 / 日志",
        ["folder"] = "文件夹",
        ["folder-open"] = "目录展开",
        ["bell"] = "通知消息",
        ["mail"] = "邮件",
        ["message"] = "消息",
        ["clock-circle"] = "定时任务",
        ["schedule"] = "日程",
        ["database"] = "数据库",
        ["cloud"] = "云服务",
        ["api"] = "接口 / API",
        ["code"] = "代码",
        ["bug"] = "调试",
        ["tool"] = "工具",
        ["plus"] = "新增",
        ["edit"] = "编辑",
        ["delete"] = "删除",
        ["search"] = "搜索",
        ["upload"] = "上传",
        ["download"] = "下载",
        ["play-circle"] = "执行",
        ["send"] = "发送",
        ["reload"] = "刷新",
        ["export"] = "导出",
        ["import"] = "导入",
        ["pie-chart"] = "饼图",
        ["bar-chart"] = "柱状图",
        ["line-chart"] = "折线图",
        ["global"] = "国际化 / 站点",
        ["shop"] = "商城 / 业务",
        ["tag"] = "标签",
        ["link"] = "链接",
        ["table"] = "表格",
        ["profile"] = "详情"
    };

    protected static readonly (string Key, string Title)[] IconCategories =
    [
        ("common", "常用后台"),
        ("all", "全部图标"),
        ("direction", "方向指示"),
        ("edit", "编辑操作"),
        ("data", "数据图表"),
        ("general", "通用业务")
    ];

    protected static readonly IconOption[] AllIcons = BuildAllIcons();

    private static IconOption[] BuildAllIcons()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        var type = typeof(IconType.Outline);

        var fieldValues = type.GetFields(flags)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => f.GetValue(null) as string);

        var propValues = type.GetProperties(flags)
            .Where(p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0)
            .Select(p => p.GetValue(null) as string);

        var values = fieldValues
            .Concat(propValues)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return values.Select(v =>
        {
            var label = CommonIconLabels.TryGetValue(v, out var cn) ? cn : v;
            var category = ClassifyIcon(v);
            return new IconOption(v, label, category);
        }).ToArray();
    }

    private static string ClassifyIcon(string v)
    {
        if (v.Contains("arrow") || v.Contains("caret") || v.Contains("left") || v.Contains("right") ||
            v.Contains("up") || v.Contains("down") || v.Contains("swap") || v.Contains("fullscreen") ||
            v.Contains("step-") || v.Contains("backward") || v.Contains("forward") || v.Contains("rollback") ||
            v.Contains("retweet") || v.Contains("enter") || v.Contains("login") || v.Contains("logout") ||
            v.Contains("menu-fold") || v.Contains("menu-unfold") || v.Contains("shrink") || v.Contains("arrows"))
            return "direction";

        if (v.Contains("edit") || v.Contains("form") || v.Contains("copy") || v.Contains("scissor") ||
            v.Contains("delete") || v.Contains("snippets") || v.Contains("diff") || v.Contains("highlight") ||
            v.Contains("align-") || v.Contains("bg-colors") || v.Contains("bold") || v.Contains("italic") ||
            v.Contains("underline") || v.Contains("strikethrough") || v.Contains("redo") || v.Contains("undo") ||
            v.Contains("zoom-") || v.Contains("font-") || v.Contains("sort-") || v.Contains("ordered-") ||
            v.Contains("unordered-") || v.Contains("plus") || v.Contains("minus") || v.Contains("check") ||
            v.Contains("close") || v.Contains("save"))
            return "edit";

        if (v.Contains("chart") || v.Contains("fund") || v.Contains("stock") || v.Contains("sliders") ||
            v.Contains("dashboard") || v.Contains("table") || v.Contains("dot-chart") || v.Contains("heat-map") ||
            v.Contains("fall") || v.Contains("rise") || v.Contains("box-plot") || v.Contains("radar"))
            return "data";

        return "general";
    }

    protected List<IconOption> FilteredIconList
    {
        get
        {
            IEnumerable<IconOption> query = _iconCategory switch
            {
                "common" => AllIcons.Where(i => CommonIconLabels.ContainsKey(i.Value)),
                "all" => AllIcons,
                _ => AllIcons.Where(i => i.Category == _iconCategory)
            };

            if (!string.IsNullOrWhiteSpace(_iconSearch))
            {
                var kw = _iconSearch.Trim();
                query = AllIcons.Where(i =>
                    i.Value.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    i.Label.Contains(kw, StringComparison.OrdinalIgnoreCase));
            }

            return query.ToList();
        }
    }

    protected void OpenIconPicker()
    {
        _iconSearch = "";
        _iconPage = 1;
        _showIconPicker = true;
    }

    protected void OnIconCategoryChanged(string key)
    {
        _iconCategory = key;
        _iconPage = 1;
    }

    protected void OnIconSearchChanged(string value)
    {
        _iconSearch = value;
        _iconPage = 1;
    }

    protected void SelectIcon(string icon)
    {
        _draftIcon = icon;
        _showIconPicker = false;
    }

    // ---- 删除确认 ----
    protected sealed record ConfirmState(string Title, string Message, Func<Task> Action);
    protected ConfirmState? _confirm;

    protected static readonly (string Text, string Value)[] Templates =
        [("导航条（Navbar）", "Navbar"), ("列表组（ListGroup）", "ListGroup"), ("链接列表（LinkList）", "LinkList")];

    protected sealed override async Task OnInitializedAsync()
    {
        L.Changed += OnLocalizationChanged;
        _user = (await AuthState.GetAuthenticationStateAsync()).User;
        await LoadPermissionsAsync();
        await LoadAsync();
    }

    private void OnLocalizationChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => L.Changed -= OnLocalizationChanged;

    private async Task LoadPermissionsAsync()
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var catalog = await client.GetDataAsync<PermissionCatalogDto>("api/permissions");
            _permissionOptions = (catalog?.Items ?? [])
                .Select(p => new PermissionOption(p.Key, $"{p.Group} · {p.Name} ({p.Key})", p.Group))
                .ToList();
        }
        catch { /* 权限目录不可用时不阻断菜单编辑 */ }
    }

    protected async Task LoadAsync()
    {
        _loading = true;
        _fatalError = null;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var menuResp = await client.GetApiAsync<MenuDto>($"api/menus/{Id}");
            _menu = menuResp.Success ? menuResp.Data : null;
            if (_menu is null)
            {
                _fatalError = "菜单不存在或已被删除。";
                return;
            }

            LoadMenuDraft();
            _items = await client.GetDataAsync<List<MenuItemDto>>($"api/menus/{Id}/items") ?? [];
            RebuildTree();
            CancelItem();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"加载失败：{ex.Message}");
            _fatalError = ex.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadMenuDraft()
    {
        _menuTitle = _menu!.Title;
        _menuTemplate = string.IsNullOrWhiteSpace(_menu.Template) ? "Navbar" : _menu.Template;
        _menuDisplayOrder = _menu.DisplayOrder;
        _menuPublished = _menu.Published;
    }

    private void RebuildTree()
    {
        var children = _items.ToLookup(i => i.ParentItemId);
        _rootNodes = children[null].OrderBy(i => i.DisplayOrder).ThenBy(i => i.CreatedAtUtc).ToList();
        // 清理已删除节点的展开态
        _expanded.RemoveWhere(id => _items.All(i => i.Id != id));
    }

    private bool HasChildren(Guid id) => _items.Any(i => i.ParentItemId == id);
    private bool IsExpanded(Guid id) => _expanded.Contains(id);

    private IEnumerable<MenuItemDto> ChildrenOf(Guid id) =>
        _items.Where(i => i.ParentItemId == id).OrderBy(i => i.DisplayOrder).ThenBy(i => i.CreatedAtUtc);

    protected void ToggleExpand(Guid id)
    {
        if (!IsExpanded(id)) _expanded.Add(id);
        else _expanded.Remove(id);
    }

    // ---------- 菜单保存 / 删除 ----------

    protected async Task SaveMenuAsync()
    {
        if (_menu is null) return;
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.PutApiAsync($"api/menus/update/{_menu.Id}", new
            {
                title = _menuTitle,
                template = _menuTemplate,
                published = _menuPublished,
                displayOrder = _menuDisplayOrder,
            });
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            _ = Message.SuccessAsync("菜单已保存");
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

    protected void DeleteMenuAsync()
    {
        if (_menu is null) return;
        _confirm = new ConfirmState("删除菜单",
            $"将删除菜单「{_menu.Title}」及其全部 {_items.Count} 个菜单项，且不可恢复。确认删除？",
            async () =>
            {
                var client = HttpClientFactory.CreateClient("api");
                var result = await client.DeleteApiAsync($"api/menus/delete/{_menu.Id}");
                if (!result.Success)
                {
                    _ = Message.ErrorAsync(result.Message);
                    return;
                }
                _ = Message.SuccessAsync("菜单已删除");
                Nav.NavigateTo("/menus");
            });
    }

    // ---------- 菜单项编辑 ----------

    protected void BeginEditItem(MenuItemDto item)
    {
        _itemMode = ItemMode.Edit;
        _editingItemId = item.Id;
        _draftParentId = item.ParentItemId;
        _draftItemTitle = item.Title;
        _draftLinkType = item.LinkType;
        _draftLinkTarget = item.LinkTarget;
        _draftIcon = item.Icon;
        _draftPermission = item.Permission;
        _draftItemOrder = item.DisplayOrder;
        _draftItemPublished = item.Published;
        _draftItemExpanded = item.ShowExpanded;
    }

    protected void BeginCreateItem(Guid? parentId, int defaultLinkType = 0)
    {
        _itemMode = ItemMode.Create;
        _editingItemId = null;
        _draftParentId = parentId;
        _draftItemTitle = "";
        _draftLinkType = defaultLinkType;
        _draftLinkTarget = "";
        _draftIcon = defaultLinkType == 3 ? "key" : "";
        _draftPermission = "";
        _draftItemOrder = 0;
        _draftItemPublished = true;
        _draftItemExpanded = false;
        if (parentId is { } pid) _expanded.Add(pid);
    }

    protected void CancelItem()
    {
        _itemMode = ItemMode.None;
        _editingItemId = null;
        _draftParentId = null;
    }

    protected async Task SaveItemAsync()
    {
        _saving = true;
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var savedEditId = _itemMode == ItemMode.Edit ? _editingItemId : null;
            if (_itemMode == ItemMode.Create)
            {
                var result = await client.PostApiAsync($"api/menus/{Id}/items/create", new
                {
                    parentItemId = _draftParentId,
                    title = _draftItemTitle,
                    linkType = _draftLinkType,
                    linkTarget = _draftLinkType is 2 or 3 ? "" : _draftLinkTarget,
                    icon = _draftIcon,
                    permission = _draftPermission,
                    published = _draftItemPublished,
                    showExpanded = _draftItemExpanded,
                });
                if (!result.Success)
                {
                    _ = Message.ErrorAsync(result.Message);
                    return;
                }
                _ = Message.SuccessAsync(_draftLinkType == 3 ? "按钮权限已创建" : "菜单项已创建");
            }
            else if (_editingItemId is { } editId)
            {
                var result = await client.PutApiAsync($"api/menus/{Id}/items/{editId}/update", new
                {
                    title = _draftItemTitle,
                    linkType = _draftLinkType,
                    linkTarget = _draftLinkType is 2 or 3 ? "" : _draftLinkTarget,
                    icon = _draftIcon,
                    permission = _draftPermission,
                    displayOrder = _draftItemOrder,
                    published = _draftItemPublished,
                    showExpanded = _draftItemExpanded,
                });
                if (!result.Success)
                {
                    _ = Message.ErrorAsync(result.Message);
                    return;
                }
                _ = Message.SuccessAsync("菜单项已保存");
            }

            await LoadAsync();
            if (savedEditId is { } keepId)
            {
                var again = _items.FirstOrDefault(i => i.Id == keepId);
                if (again is not null) BeginEditItem(again);
            }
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

    protected Task MoveItemAsync(MenuItemDto node, int direction)
        => MoveItemCoreAsync(node, direction);

    private async Task MoveItemCoreAsync(MenuItemDto node, int direction)
    {
        try
        {
            var client = HttpClientFactory.CreateClient("api");
            var result = await client.PostApiAsync($"api/menus/{Id}/items/{node.Id}/move", new { direction });
            if (!result.Success)
            {
                _ = Message.ErrorAsync(result.Message);
                return;
            }
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _ = Message.ErrorAsync($"移动失败：{ex.Message}");
        }
    }

    protected void AskDeleteItem(MenuItemDto node)
    {
        var count = CountSubtree(node.Id);
        _confirm = new ConfirmState("删除菜单项",
            count > 1
                ? $"将删除「{node.Title}」及其 {count - 1} 个下级菜单项，且不可恢复。确认删除？"
                : $"将删除菜单项「{node.Title}」，且不可恢复。确认删除？",
            async () =>
            {
                var client = HttpClientFactory.CreateClient("api");
                var result = await client.DeleteApiAsync($"api/menus/{Id}/items/{node.Id}/delete");
                if (!result.Success)
                {
                    _ = Message.ErrorAsync(result.Message);
                    return;
                }
                _ = Message.SuccessAsync("菜单项已删除");
                if (_editingItemId == node.Id) CancelItem();
                await LoadAsync();
            });
    }

    protected async Task ConfirmAsync()
    {
        if (_confirm is null) return;
        _saving = true;
        try
        {
            await _confirm.Action();
            _confirm = null;
        }
        finally
        {
            _saving = false;
        }
    }

    private int CountSubtree(Guid id)
    {
        var byParent = _items.ToLookup(i => i.ParentItemId);
        int Count(Guid current)
        {
            var n = 1;
            foreach (var child in byParent[current]) n += Count(child.Id);
            return n;
        }
        return Count(id);
    }

    /// <summary>递归渲染树节点（左树）：折叠箭头 + 选中标签 + 行尾操作（上移/下移/子项/删除）；子级容器缩进带导轨。</summary>
    protected RenderFragment RenderNode(MenuItemDto node) => builder =>
    {
        RenderFragment TooltipButton(string title, string icon, EventCallback<MouseEventArgs> onClick, bool danger = false) => b =>
        {
            b.OpenComponent<Tooltip>(0);
            b.AddAttribute(1, "Title", title);
            b.AddAttribute(2, "ChildContent", (RenderFragment)(inner =>
            {
                inner.OpenComponent<Button>(0);
                inner.AddAttribute(1, "Type", ButtonType.Text);
                inner.AddAttribute(2, "Size", ButtonSize.Small);
                inner.AddAttribute(3, "Icon", icon);
                if (danger) inner.AddAttribute(4, "Danger", true);
                inner.AddAttribute(5, "OnClick", onClick);
                inner.CloseComponent();
            }));
            b.CloseComponent();
        };

        builder.OpenElement(0, "div");

        builder.OpenElement(1, "div");
        builder.AddAttribute(2, "class", GetRowClass(node));

        if (HasChildren(node.Id))
        {
            builder.OpenElement(3, "button");
            builder.AddAttribute(4, "type", "button");
            builder.AddAttribute(5, "class", "tree-toggle");
            builder.AddAttribute(6, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, _ => ToggleExpand(node.Id)));
            builder.AddAttribute(7, "title", L.T("menus.edit.toggleExpand", "展开 / 折叠"));
            builder.OpenComponent<Icon>(8);
            builder.AddAttribute(9, "Type", IsExpanded(node.Id) ? "down" : "right");
            builder.CloseComponent();
            builder.CloseElement();
        }
        else
        {
            builder.OpenElement(10, "span");
            builder.AddAttribute(11, "class", "tree-toggle spacer");
            builder.CloseElement();
        }

        builder.OpenElement(12, "span");
        builder.AddAttribute(13, "class", "tree-label");
        builder.AddAttribute(14, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, _ => BeginEditItem(node)));
        if (!string.IsNullOrWhiteSpace(node.Icon))
        {
            builder.OpenComponent<Icon>(15);
            builder.AddAttribute(16, "Type", NormalizeIcon(node.Icon));
            builder.AddAttribute(17, "Theme", IconThemeType.Outline);
            builder.CloseComponent();
        }
        builder.OpenElement(18, "span");
        builder.AddAttribute(19, "class", "tree-title");
        builder.AddContent(20, node.Title);
        builder.CloseElement();
        if (node.LinkType == 3)
        {
            builder.OpenComponent<Tag>(21);
            builder.AddAttribute(22, "Color", TagColor.Purple);
            builder.AddAttribute(23, "Style", "margin-inline-end: 0;");
            builder.AddContent(24, L.T("menus.edit.buttonTag", "按钮"));
            builder.CloseComponent();
        }
        if (!string.IsNullOrWhiteSpace(node.Permission))
        {
            builder.OpenComponent<Tag>(25);
            builder.AddAttribute(26, "Color", TagColor.Blue);
            builder.AddAttribute(27, "Style", "margin-inline-end: 0; font-size: 11px;");
            builder.AddContent(28, node.Permission);
            builder.CloseComponent();
        }
        if (!node.Published)
        {
            builder.OpenComponent<Tag>(29);
            builder.AddAttribute(30, "Color", TagColor.Default);
            builder.AddAttribute(31, "Style", "margin-inline-end: 0;");
            builder.AddContent(32, L.T("common.disabled", "停用"));
            builder.CloseComponent();
        }
        builder.CloseElement();

        if (Can("Menus.Manage"))
        {
            builder.OpenElement(33, "span");
            builder.AddAttribute(34, "class", "tree-actions");

            builder.AddContent(35, TooltipButton(L.T("menus.edit.moveUp", "上移"), "arrow-up",
                EventCallback.Factory.Create<MouseEventArgs>(this, () => MoveItemAsync(node, -1))));
            builder.AddContent(36, TooltipButton(L.T("menus.edit.moveDown", "下移"), "arrow-down",
                EventCallback.Factory.Create<MouseEventArgs>(this, () => MoveItemAsync(node, 1))));
            if (node.LinkType == 0)
            {
                builder.AddContent(37, TooltipButton(L.T("menus.edit.addButton", "添加按钮权限"), "key",
                    EventCallback.Factory.Create<MouseEventArgs>(this, _ => BeginCreateItem(node.Id, 3))));
            }
            if (node.LinkType != 3)
            {
                builder.AddContent(38, TooltipButton(L.T("menus.edit.addChild", "添加子项"), "plus",
                    EventCallback.Factory.Create<MouseEventArgs>(this, _ => BeginCreateItem(node.Id, 0))));
            }
            builder.AddContent(39, TooltipButton(L.T("common.delete", "删除"), "delete",
                EventCallback.Factory.Create<MouseEventArgs>(this, _ => AskDeleteItem(node)), danger: true));

            builder.CloseElement();
        }

        builder.CloseElement();

        if (IsExpanded(node.Id))
        {
            builder.OpenElement(40, "div");
            builder.AddAttribute(41, "class", "tree-children");
            foreach (var child in ChildrenOf(node.Id))
                builder.AddContent(42, RenderNode(child));
            builder.CloseElement();
        }

        builder.CloseElement();
    };

    private string GetRowClass(MenuItemDto node)
    {
        var cls = node.LinkType == 2 ? "tree-row header" : "tree-row"; // LinkType 2 = 分组头
        return _editingItemId == node.Id && _itemMode == ItemMode.Edit ? $"{cls} selected" : cls;
    }

    private string ParentTitle(Guid? parentId) =>
        _items.FirstOrDefault(i => i.Id == parentId)?.Title ?? "";

    private static string MapNodeIcon(MenuItemDto node) =>
        NormalizeIcon(node.Icon, node.LinkType == 2 ? "folder" : node.LinkType == 3 ? "key" : "file");

    private static string NormalizeIcon(string? icon, string fallback = "appstore") => (icon?.Trim().ToLowerInvariant()) switch
    {
        null or "" => fallback,
        "home" or "dashboard" => "dashboard",
        "modules" or "puzzle" => "appstore",
        "users" or "user" => "user",
        "shield" => "safety-certificate",
        "menus" or "menu" => "menu",
        "gear" or "settings" or "setting" => "setting",
        "audit" => "audit",
        "folder" or "files" => "folder",
        "bell" or "notifications" => "bell",
        "clock" or "tasks" => "clock-circle",
        var other => other.StartsWith("bi-") ? "appstore" : other
    };
}
