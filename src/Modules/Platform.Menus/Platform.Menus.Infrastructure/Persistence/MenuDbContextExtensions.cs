using BlazorBoilerplate.Persistence;
using Microsoft.EntityFrameworkCore;
using Platform.Menus.Domain;
using BlazorBoilerplate.Abstractions;

namespace Platform.Menus.Infrastructure;

/// <summary>
/// <see cref="MenuDbContext"/> 扩展方法：提供模块菜单频道同步与移除等基础设施操作。
/// </summary>
public static class MenuDbContextExtensions
{
    public const string AdminSidebarName = "admin-sidebar";

    /// <summary>
    /// 同步某模块在 <c>sf:menus/upsert/{moduleId}</c> 频道公告的菜单进 admin-sidebar（幂等）。
    /// 项 SystemName 强制归一为 "{moduleId}/" 前缀（防跨模块撞键）；分组标题（Header）自动生成；
    /// 本模块上次声明但本次已消失的系统项连子树清理。手工创建的项（SystemName 为空）不受影响。
    /// </summary>
    public static async Task SyncModuleMenusAsync(
        this MenuDbContext db,
        string moduleId,
        ManifestMenuItem[] items,
        int moduleOrder = 0,
        IReadOnlyList<PermissionDescriptor>? permissionCatalog = null,
        CancellationToken ct = default)
    {
        if (items.Length == 0)
        {
            await db.RemoveModuleMenusAsync(moduleId, ct);
            return;
        }

        if (db.Database.IsRelational())
            await db.Database.EnsureSchemaAsync(ct);

        var menu = await EnsureAdminSidebarAsync(db, ct);
        var modulePrefix = $"{moduleId}/";

        // 1. 载荷规范化：systemName 补前缀、分组归一、无效项跳过
        var incoming = new List<(string SystemName, ManifestMenuItem Item, string? Group)>();
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Path))
                continue;
            var systemName = (item.SystemName ?? "").Trim();
            if (systemName.Length == 0 || !systemName.StartsWith(modulePrefix, StringComparison.Ordinal))
                systemName = modulePrefix + systemName;
            incoming.Add((systemName, item,
                string.IsNullOrWhiteSpace(item.Group) ? null : item.Group.Trim()));
        }

        // 2. 分组头 upsert：组头为 "group/{组名}" 系统项；新组头排序 = 公告模块的 displayOrder；
        //    已存在的头保持现状（用户的手工顺序调整不被公告覆盖）
        var existingItems = await db.Items.Where(i => i.MenuId == menu.Id).ToListAsync(ct);
        foreach (var group in incoming.Select(i => i.Group).Where(g => g is not null).Cast<string>().Distinct())
        {
            var headerName = $"group/{group}";
            if (existingItems.Any(r => r.SystemName == headerName))
                continue;
            var header = MenuItem.Create(menu.Id, null, group,
                MenuItemLinkType.Header, "", displayOrder: moduleOrder, showExpanded: true,
                systemName: headerName);
            db.Items.Add(header);
            existingItems.Add(header);
        }

        // 3. 菜单项 upsert：挂到分组头下（无分组挂根级）
        var incomingNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (systemName, item, group) in incoming)
        {
            incomingNames.Add(systemName);
            var parentId = group is null
                ? null
                : existingItems.FirstOrDefault(r => r.SystemName == $"group/{group}")?.Id;

            var normalizedPath = item.Path.StartsWith('/') ? item.Path : "/" + item.Path;
            var existing = existingItems.FirstOrDefault(r => r.SystemName == systemName);
            if (existing is null)
            {
                existing = MenuItem.Create(menu.Id, parentId, item.Title,
                    MenuItemLinkType.Route, normalizedPath, item.Icon, item.DisplayOrder,
                    published: true, showExpanded: true,
                    systemName: systemName, permission: item.Permission);
                db.Items.Add(existing);
                existingItems.Add(existing);
            }
            else
            {
                existing.SyncFromModule(parentId, item.Title, MenuItemLinkType.Route, normalizedPath,
                    item.Icon, item.Permission, item.DisplayOrder, published: true);
            }

            // 3.5 自动同步按钮权限子节点：根据菜单项 Permission 的资源前缀（如 Identity.Users.Read → Identity.Users.*），
            // 把同资源下的非只读操作权限挂载为该菜单下的按钮节点
            if (permissionCatalog is { Count: > 0 } && !string.IsNullOrWhiteSpace(item.Permission))
            {
                var lastDot = item.Permission.LastIndexOf('.');
                if (lastDot > 0)
                {
                    var resourcePrefix = item.Permission[..(lastDot + 1)];
                    var buttonPerms = permissionCatalog
                        .Where(p => p.Key.StartsWith(resourcePrefix, StringComparison.OrdinalIgnoreCase)
                                    && !string.Equals(p.Key, item.Permission, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var btnOrder = 0;
                    foreach (var perm in buttonPerms)
                    {
                        var btnSystemName = $"{systemName}/btn/{perm.Key.ToLowerInvariant()}";
                        incomingNames.Add(btnSystemName);

                        var btnItem = existingItems.FirstOrDefault(r => r.SystemName == btnSystemName);
                        if (btnItem is null)
                        {
                            btnItem = MenuItem.Create(menu.Id, existing.Id, perm.Name,
                                MenuItemLinkType.Button, "", InferButtonIcon(perm.Key), btnOrder,
                                published: true, showExpanded: false,
                                systemName: btnSystemName, permission: perm.Key);
                            db.Items.Add(btnItem);
                            existingItems.Add(btnItem);
                        }
                        else
                        {
                            btnItem.SyncFromModule(existing.Id, perm.Name, MenuItemLinkType.Button, "",
                                InferButtonIcon(perm.Key), perm.Key, btnOrder, published: true);
                        }
                        btnOrder++;
                    }
                }
            }
        }
        await db.SaveChangesAsync(ct);

        // 4. 清理：本模块声明过但本次公告已消失的系统项 → 连子树删除
        var staleRoots = existingItems
            .Where(r => r.SystemName.StartsWith(modulePrefix, StringComparison.Ordinal)
                        && !incomingNames.Contains(r.SystemName))
            .Select(r => r.Id).ToList();
        var all = existingItems.Select(r => (r.Id, r.ParentItemId)).ToList();
        var doomed = new List<Guid>();
        foreach (var id in staleRoots)
            doomed.AddRange(CollectSubtree(all, id));
        doomed = doomed.Distinct().ToList();
        if (doomed.Count > 0)
            await db.Items.Where(i => doomed.Contains(i.Id)).ExecuteDeleteAsync(ct);

        await PruneEmptyGroupHeadersAsync(db, menu.Id, ct);
    }

    /// <summary>
    /// 移除某模块在 admin-sidebar 的全部菜单项（模块停机 remove 事件）：
    /// 删除 "{moduleId}/" 前缀系统项及子树，随后清理失去成员的分组头。
    /// </summary>
    public static async Task RemoveModuleMenusAsync(
        this MenuDbContext db,
        string moduleId,
        CancellationToken ct = default)
    {
        if (db.Database.IsRelational())
            await db.Database.EnsureSchemaAsync(ct);

        var menu = await EnsureAdminSidebarAsync(db, ct);

        var existingItems = await db.Items.Where(i => i.MenuId == menu.Id).ToListAsync(ct);
        var moduleRoots = existingItems
            .Where(r => r.SystemName.StartsWith($"{moduleId}/", StringComparison.Ordinal))
            .Select(r => r.Id).ToList();
        var all = existingItems.Select(r => (r.Id, r.ParentItemId)).ToList();
        var doomed = new List<Guid>();
        foreach (var id in moduleRoots)
            doomed.AddRange(CollectSubtree(all, id));
        doomed = doomed.Distinct().ToList();
        if (doomed.Count > 0)
            await db.Items.Where(i => doomed.Contains(i.Id)).ExecuteDeleteAsync(ct);

        await PruneEmptyGroupHeadersAsync(db, menu.Id, ct);
    }

    // 根级项 ParentItemId 为 null，不能作字典 key（ArgumentNullException）；
    // 菜单项规模有限，直接线性扫描构建子树
    private static List<Guid> CollectSubtree(List<(Guid Id, Guid? Parent)> all, Guid rootId)
    {
        var result = new List<Guid>();
        var stack = new Stack<Guid>();
        stack.Push(rootId);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            result.Add(current);
            foreach (var (id, parent) in all)
                if (parent == current) stack.Push(id);
        }
        return result;
    }

    private static string InferButtonIcon(string permissionKey)
    {
        var lower = permissionKey.ToLowerInvariant();
        if (lower.EndsWith(".create") || lower.EndsWith(".add")) return "plus";
        if (lower.EndsWith(".update") || lower.EndsWith(".edit") || lower.EndsWith(".write")) return "edit";
        if (lower.EndsWith(".delete") || lower.EndsWith(".remove")) return "delete";
        if (lower.EndsWith(".upload")) return "upload";
        if (lower.EndsWith(".run") || lower.EndsWith(".execute")) return "play-circle";
        if (lower.EndsWith(".send")) return "send";
        if (lower.EndsWith(".manage")) return "setting";
        return "key";
    }

    /// <summary>清理没有任何子项的分组头（成员全部消失后，组头不应残留）。</summary>
    private static async Task PruneEmptyGroupHeadersAsync(MenuDbContext db, Guid menuId, CancellationToken ct)
    {
        var remaining = await db.Items.AsNoTracking()
            .Where(i => i.MenuId == menuId)
            .Select(i => new { i.Id, i.ParentItemId, i.SystemName })
            .ToListAsync(ct);
        var emptyHeaders = remaining
            .Where(r => r.SystemName.StartsWith("group/")
                        && remaining.All(c => c.ParentItemId != r.Id))
            .Select(r => r.Id)
            .ToList();
        if (emptyHeaders.Count > 0)
            await db.Items.Where(i => emptyHeaders.Contains(i.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>确保 admin-sidebar 系统菜单存在（幂等）。</summary>
    private static async Task<Menu> EnsureAdminSidebarAsync(MenuDbContext db, CancellationToken ct)
    {
        var menu = await db.Menus.FirstOrDefaultAsync(m => m.SystemName == AdminSidebarName, ct);
        if (menu is null)
        {
            menu = Menu.Create(AdminSidebarName, "管理侧栏", "Navbar",
                published: true, displayOrder: 0, isSystemMenu: true);
            db.Menus.Add(menu);
            await db.SaveChangesAsync(ct);
        }
        return menu;
    }
}
