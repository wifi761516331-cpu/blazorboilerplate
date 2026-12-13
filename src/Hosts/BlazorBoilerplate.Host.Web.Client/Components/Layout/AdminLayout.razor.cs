using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using AntDesign;
using AntDesign.ProLayout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Host.Web.Client.Auth;
using BlazorBoilerplate.Host.Web.Client.Services;

namespace BlazorBoilerplate.Host.Web.Client.Components.Layout;

public partial class AdminLayout : LayoutComponentBase, IDisposable
{
    private bool _collapsed;
    private bool _disposed;
    private List<SidebarItem> _cachedSidebarItems = [];
    private MenuDataItem[] _menuData = [];
    private ClaimsPrincipal _currentUser = new(new ClaimsIdentity());

    [Inject] private ReuseTabsService TabService { get; set; } = default!;
    [Inject] private IHttpClientFactory HttpClientFactory { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IModuleFrontendControl Frontend { get; set; } = default!;
    [Inject] private IMessageService Message { get; set; } = default!;
    [Inject] private ILocalizationService L { get; set; } = default!;
    [Inject] private ISiteSettingsService SiteSettings { get; set; } = default!;
    [Inject] private ISlotWidgetStateService SlotState { get; set; } = default!;
    [Inject] private UserThemePreferenceService ThemeService { get; set; } = default!;

    private LinkItem[] ResolvedLinks =>
    [
        new LinkItem
        {
            Key = "brand",
            Title = ResolvedSiteTitle,
            Href = "/",
            BlankTarget = false
        },
        new LinkItem
        {
            Key = "Ant Design Blazor",
            Title = "Ant Design Blazor",
            Href = "https://antblazor.com",
            BlankTarget = true
        }
    ];

    /// <summary>站点标题：若仍为默认值则跟随当前界面语言切换（轻搭平台 / QingDa Platform），若管理员在系统设置中自定义则尊重自定义值。</summary>
    private string ResolvedSiteTitle =>
        string.IsNullOrWhiteSpace(SiteSettings.SiteTitle) ||
        string.Equals(SiteSettings.SiteTitle, "轻搭平台", StringComparison.Ordinal) ||
        string.Equals(SiteSettings.SiteTitle, "BlazorBoilerplate", StringComparison.OrdinalIgnoreCase)
            ? L.T("brand.name", "轻搭平台")
            : SiteSettings.SiteTitle;

    /// <summary>页脚版权：默认跟随语言切换，自定义时原样显示。</summary>
    private string ResolvedCopyright =>
        string.IsNullOrWhiteSpace(SiteSettings.Copyright) ||
        string.Equals(SiteSettings.Copyright, "2026 轻搭平台", StringComparison.Ordinal) ||
        string.Equals(SiteSettings.Copyright, "2026 BlazorBoilerplate", StringComparison.OrdinalIgnoreCase)
            ? L.T("brand.copyright", "2026 轻搭平台")
            : SiteSettings.Copyright;

    private sealed record SidebarItem(
        Guid Id, Guid? ParentItemId, string Title, string? SystemName,
        int LinkType, string LinkTarget, string Icon, string Permission,
        int DisplayOrder, bool Published, bool ShowExpanded);

    protected override async Task OnInitializedAsync()
    {
        _currentUser = (await AuthState.GetAuthenticationStateAsync()).User;
        Nav.LocationChanged += OnLocationChanged;
        Frontend.Changed += OnFrontendChanged;
        L.Changed += OnLocalizationChanged;
        SiteSettings.Changed += OnSiteSettingsChanged;
        ThemeService.Changed += OnThemeChanged;
        SlotState.Changed += OnThemeChanged;

        if (!GuardCurrentRoute(Nav.Uri))
            return;

        await Task.WhenAll(L.InitializeAsync(), SiteSettings.LoadAsync(), SlotState.LoadAsync());
        await ThemeService.LoadAsync();
        _menuData = await LoadMenuDataAsync(_currentUser);
        SyncLocalizedTabTitles();
    }

    private MenuTheme ResolvedNavTheme =>
        string.Equals(ThemeService.Current.NavTheme, "light", StringComparison.OrdinalIgnoreCase)
            ? MenuTheme.Light
            : MenuTheme.Dark;

    private AntDesign.ProLayout.Layout ResolvedLayout =>
        (ThemeService.Current.Layout?.Trim().ToLowerInvariant()) switch
        {
            "top" => AntDesign.ProLayout.Layout.Top,
            "mix" => AntDesign.ProLayout.Layout.Mix,
            _ => AntDesign.ProLayout.Layout.Side
        };

    private void OnSiteSettingsChanged()
    {
        if (_disposed) return;
        ThemeService.SyncFromSiteDefaultsIfNotOverridden();
        _ = InvokeAsync(StateHasChanged);
    }

    private bool HasSlot(string slotName) =>
        SlotState.PreviewZones ||
        Frontend.GetSlotEntries(slotName).Any(e =>
            SlotState.IsEnabled(e.EffectiveKey) &&
            (string.IsNullOrWhiteSpace(e.RequiredPermission) ||
             (_currentUser.Identity?.IsAuthenticated == true && _currentUser.HasPermission(e.RequiredPermission))));

    private void OnThemeChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(StateHasChanged);
    }

    private void OnLocalizationChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            _menuData = BuildMenuTree(_cachedSidebarItems, _currentUser);
            SyncLocalizedTabTitles();
            StateHasChanged();
        });
    }

    private static readonly PropertyInfo? ReuseTabUrlProp =
        typeof(ReuseTabsPageItem).GetProperty("Url", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private void SyncLocalizedTabTitles()
    {
        try
        {
            var changed = false;
            foreach (var page in TabService.Pages)
            {
                var url = ReuseTabUrlProp?.GetValue(page) as string;
                var path = NormalizeTabPath(url);
                var title = ResolveTabTitle(path);
                if (title is not null)
                {
                    page.Title = b => b.AddContent(0, title);
                    changed = true;
                }
            }
            if (changed)
                TabService.Update();
        }
        catch { /* ReuseTabs 未就绪时忽略 */ }
    }

    private static string NormalizeTabPath(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "/";
        var path = url.Split('?', '#')[0].Trim();
        if (!path.StartsWith('/')) path = "/" + path;
        return path.Length > 1 ? path.TrimEnd('/').ToLowerInvariant() : "/";
    }

    private string? ResolveTabTitle(string path) => path switch
    {
        "/" => L.T("dashboard.title", "工作台"),
        "/modules" => L.T("nav.modules", "模块管理"),
        "/users" => L.T("identity.users.title", "用户管理"),
        "/roles" => L.T("identity.roles.title", "角色管理"),
        "/organizations" => L.T("identity.organizations.title", "组织机构"),
        "/menus" => L.T("menus.title", "菜单管理"),
        var p when p.StartsWith("/menus/") => L.T("menus.edit.title", "编辑菜单项"),
        "/settings" => L.T("settings.title", "系统设置"),
        "/audit" => L.T("auditing.title", "审计日志"),
        "/files" => L.T("files.title", "文件管理"),
        "/notifications" => L.T("notifications.title", "通知消息"),
        "/tasks" => L.T("tasks.title", "定时任务"),
        "/localization" => L.T("localization.title", "语言管理"),
        "/demo" => L.T("demo.title", "开发示例"),
        "/account/center" => L.T("nav.account.center", "个人中心"),
        "/account/settings" => L.T("nav.account.settings", "个人设置"),
        _ => null
    };

    private void OnFrontendChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(async () =>
        {
            if (_disposed) return;
            _menuData = await LoadMenuDataAsync(_currentUser);
            if (!_disposed)
                StateHasChanged();
        });
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        _ = InvokeAsync(() =>
        {
            GuardCurrentRoute(e.Location);
            SyncLocalizedTabTitles();
        });
    }

    private bool GuardCurrentRoute(string uri)
    {
        var path = new Uri(uri).AbsolutePath;
        if (path.StartsWith("/login", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/setup", StringComparison.OrdinalIgnoreCase))
            return true;

        if (_currentUser.Identity?.IsAuthenticated != true)
        {
            var returnUrl = path == "/" ? "/login" : $"/login?returnUrl={Uri.EscapeDataString(path)}";
            Nav.NavigateTo(returnUrl, forceLoad: true);
            return false;
        }

        if (Frontend.TryGetPagePermission(path, out var requiredPerm) && !_currentUser.HasPermission(requiredPerm))
        {
            _ = Message.WarningAsync("您没有访问该页面的权限");
            Nav.NavigateTo("/", replace: true);
            return false;
        }

        return true;
    }

    private async Task<MenuDataItem[]> LoadMenuDataAsync(ClaimsPrincipal user)
    {
        try
        {
            var http = HttpClientFactory.CreateClient("api");
            var items = await http.GetDataAsync<List<SidebarItem>>("api/menus/sidebar/admin-sidebar") ?? [];
            _cachedSidebarItems = items;
            return BuildMenuTree(items, user);
        }
        catch (ApiRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            if (!_disposed)
                Nav.NavigateTo("/login?expired=1", forceLoad: true);
            return [];
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 会话已过期：带 expired=1 强制整页跳登录页，由 Web 宿主清除失效 Cookie 后渲染登录页（避免 / ↔ /login 死循环）
            if (!_disposed)
                Nav.NavigateTo("/login?expired=1", forceLoad: true);
            return [];
        }
        catch
        {
            // API 不可达或未安装时降级为默认导航
        }

        return BuildFallbackMenu();
    }

    private MenuDataItem[] BuildMenuTree(List<SidebarItem> items, ClaimsPrincipal user)
    {
        var visible = items
            .Where(i => i.Published && i.LinkType != 3 && Can(user, i.Permission))
            .OrderBy(i => i.DisplayOrder)
            .ToList();

        var byParent = visible
            .Where(i => i.ParentItemId is not null)
            .GroupBy(i => i.ParentItemId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.DisplayOrder).ToList());

        var result = new List<MenuDataItem>();
        foreach (var item in visible.Where(i => i.ParentItemId is null))
        {
            if (item.LinkType == 2) // Header 分组 → Ant Pro SubMenu
            {
                var children = byParent.TryGetValue(item.Id, out var list) ? list : [];
                if (children.Count == 0)
                    continue;

                var groupKey = string.IsNullOrWhiteSpace(item.SystemName) ? item.Id.ToString("N") : item.SystemName;
                result.Add(new MenuDataItem
                {
                    Key = groupKey,
                    Path = $"/group/{groupKey}",
                    Name = TranslateMenuTitle(item.SystemName, item.Title),
                    Icon = ResolveGroupIcon(item.SystemName, item.Icon),
                    Children = children.Select(ToMenuDataItem).ToArray()
                });
            }
            else
            {
                var menuItem = ToMenuDataItem(item);
                if (byParent.TryGetValue(item.Id, out var children) && children.Count > 0)
                    menuItem.Children = children.Select(ToMenuDataItem).ToArray();
                result.Add(menuItem);
            }
        }

        if (result.Count > 0)
        {
            AppendAccountMenu(result);
            return [.. result];
        }

        return BuildFallbackMenu();
    }

    private MenuDataItem[] BuildFallbackMenu()
    {
        var fallback = new List<MenuDataItem>
        {
            new() { Path = "/", Match = NavLinkMatch.All, Name = L.T("nav.dashboard", "仪表盘"), Key = "dashboard", Icon = "dashboard" },
            new() { Path = "/modules", Match = NavLinkMatch.Prefix, Name = L.T("nav.modules", "模块管理"), Key = "modules", Icon = "appstore" }
        };
        AppendAccountMenu(fallback);
        return [.. fallback];
    }

    private void AppendAccountMenu(List<MenuDataItem> items)
    {
        if (items.Any(m => string.Equals(m.Key, "account", StringComparison.OrdinalIgnoreCase)))
            return;

        items.Add(new MenuDataItem
        {
            Key = "account",
            Path = "/account",
            Name = L.T("menu.group.account", "个人账户"),
            Icon = "user",
            Children =
            [
                new MenuDataItem
                {
                    Key = "account.center",
                    Path = "/account/center",
                    Match = NavLinkMatch.Prefix,
                    Name = L.T("nav.account.center", "个人中心")
                },
                new MenuDataItem
                {
                    Key = "account.settings",
                    Path = "/account/settings",
                    Match = NavLinkMatch.Prefix,
                    Name = L.T("nav.account.settings", "个人设置")
                }
            ]
        });
    }

    private MenuDataItem ToMenuDataItem(SidebarItem item)
    {
        var path = string.IsNullOrWhiteSpace(item.LinkTarget) ? "/" : item.LinkTarget;
        return new MenuDataItem
        {
            Path = path,
            Match = path == "/" ? NavLinkMatch.All : NavLinkMatch.Prefix,
            Name = TranslateMenuTitle(item.SystemName, item.Title),
            Key = string.IsNullOrWhiteSpace(item.SystemName) ? item.Id.ToString("N") : item.SystemName,
            Icon = MapIcon(item.Icon, fallback: "file")
        };
    }

    private string TranslateMenuTitle(string? systemName, string fallback) => (systemName?.ToLowerInvariant()) switch
    {
        "group/概览" or "group/工作概览" => L.T("menu.group.overview", "工作概览"),
        "group/用户与权限" or "group/权限管理" => L.T("menu.group.identity", "权限管理"),
        "group/平台" or "group/系统管理" => L.T("menu.group.platform", "系统管理"),
        "core/dashboard" => L.T("nav.dashboard", fallback),
        "core/modules" => L.T("nav.modules", fallback),
        "identity/users" => L.T("identity.users.title", fallback),
        "identity/roles" => L.T("identity.roles.title", fallback),
        "identity/organizations" => L.T("identity.organizations.title", fallback),
        "menus/menus" => L.T("menus.title", fallback),
        "settings/settings" => L.T("settings.title", fallback),
        "auditing/auditing" or "auditing/audit" => L.T("auditing.title", fallback),
        "files/files" => L.T("files.title", fallback),
        "notifications/notifications" => L.T("notifications.title", fallback),
        "tasks/tasks" => L.T("tasks.title", fallback),
        "localization/localization" => L.T("localization.title", fallback),
        "demo/demo" => L.T("demo.title", fallback),
        _ => fallback
    };

    private static bool Can(ClaimsPrincipal user, string? permission) =>
        string.IsNullOrWhiteSpace(permission) ||
        (user.Identity?.IsAuthenticated == true && user.HasPermission(permission));

    private static string ResolveGroupIcon(string? systemName, string? icon)
    {
        if (!string.IsNullOrWhiteSpace(icon))
            return MapIcon(icon, fallback: "appstore");

        return (systemName?.ToLowerInvariant()) switch
        {
            "group/概览" or "group/工作概览" => "home",
            "group/用户与权限" or "group/权限管理" => "lock",
            "group/平台" or "group/系统管理" => "control",
            _ => "appstore"
        };
    }

    private static string MapIcon(string? icon, string fallback) => (icon?.Trim().ToLowerInvariant()) switch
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
        "global" or "localization" => "global",
        var other => other
    };

    private void Toggle() => _collapsed = !_collapsed;

    private void Reload() => TabService.ReloadPage();

    public void Dispose()
    {
        _disposed = true;
        Nav.LocationChanged -= OnLocationChanged;
        Frontend.Changed -= OnFrontendChanged;
        L.Changed -= OnLocalizationChanged;
        SiteSettings.Changed -= OnSiteSettingsChanged;
        ThemeService.Changed -= OnThemeChanged;
        SlotState.Changed -= OnThemeChanged;
    }
}
