using Microsoft.EntityFrameworkCore;
using Platform.Menus.Domain;
using BlazorBoilerplate.Cqrs;

namespace Platform.Menus.Application;

// ---------- 菜单集 ----------

/// <summary>命令：创建菜单集。</summary>
public sealed record CreateMenuCommand(string SystemName, string Title, string Template,
    bool Published, int DisplayOrder) : ICommand<Guid>;

public sealed class CreateMenuHandler(IMenuDbContext db) : ICommandHandler<CreateMenuCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateMenuCommand command, CancellationToken ct = default)
    {
        var systemName = command.SystemName.Trim();
        if (await db.Menus.AnyAsync(m => m.SystemName == systemName, ct))
            throw new DomainRuleException($"菜单系统名 '{systemName}' 已存在。");

        var menu = Menu.Create(systemName, command.Title, command.Template,
            command.Published, command.DisplayOrder);
        db.Menus.Add(menu);
        await db.SaveChangesAsync(ct);
        return menu.Id;
    }
}

/// <summary>命令：更新菜单集（标题 / 模板 / 启停 / 排序）。</summary>
public sealed record UpdateMenuCommand(Guid Id, string Title, string Template,
    bool Published, int DisplayOrder) : ICommand;

public sealed class UpdateMenuHandler(IMenuDbContext db) : ICommandHandler<UpdateMenuCommand>
{
    public async Task HandleAsync(UpdateMenuCommand command, CancellationToken ct = default)
    {
        var menu = await db.Menus.FirstOrDefaultAsync(m => m.Id == command.Id, ct)
                   ?? throw new DomainRuleException("菜单不存在或已被删除。");
        menu.Update(command.Title, command.Template, command.Published, command.DisplayOrder);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：删除菜单集（系统菜单不可删；连同全部菜单项）。</summary>
public sealed record DeleteMenuCommand(Guid Id) : ICommand;

public sealed class DeleteMenuHandler(IMenuDbContext db) : ICommandHandler<DeleteMenuCommand>
{
    public async Task HandleAsync(DeleteMenuCommand command, CancellationToken ct = default)
    {
        var menu = await db.Menus.FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (menu is null) return;
        if (menu.IsSystemMenu)
            throw new DomainRuleException("系统菜单不可删除。");

        await db.Items.Where(i => i.MenuId == command.Id).ExecuteDeleteAsync(ct);
        await db.Menus.Where(m => m.Id == command.Id).ExecuteDeleteAsync(ct);
    }
}

// ---------- 菜单项 ----------

/// <summary>命令：创建菜单项（自动排到同级末尾）。</summary>
public sealed record CreateMenuItemCommand(Guid MenuId, Guid? ParentItemId, string Title,
    MenuItemLinkType LinkType, string LinkTarget, string Icon, bool Published,
    bool ShowExpanded, string Permission = "") : ICommand<Guid>;

public sealed class CreateMenuItemHandler(IMenuDbContext db) : ICommandHandler<CreateMenuItemCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateMenuItemCommand command, CancellationToken ct = default)
    {
        if (!await db.Menus.AnyAsync(m => m.Id == command.MenuId, ct))
            throw new DomainRuleException("所属菜单不存在或已被删除。");
        if (command.ParentItemId is { } parentId
            && !await db.Items.AnyAsync(i => i.Id == parentId, ct))
            throw new DomainRuleException("父级菜单项不存在或已被删除。");

        var max = await db.Items.AsNoTracking()
            .Where(i => i.MenuId == command.MenuId && i.ParentItemId == command.ParentItemId)
            .MaxAsync(i => (int?)i.DisplayOrder, ct);
        var order = (max ?? -1) + 1;

        var item = MenuItem.Create(command.MenuId, command.ParentItemId, command.Title,
            command.LinkType, command.LinkTarget, command.Icon, order,
            command.Published, command.ShowExpanded, permission: command.Permission);
        db.Items.Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }
}

/// <summary>命令：更新菜单项（树位置不变，调整走移动语义）。</summary>
public sealed record UpdateMenuItemCommand(Guid Id, string Title, MenuItemLinkType LinkType,
    string LinkTarget, string Icon, int DisplayOrder, bool Published,
    bool ShowExpanded, string Permission = "") : ICommand;

public sealed class UpdateMenuItemHandler(IMenuDbContext db) : ICommandHandler<UpdateMenuItemCommand>
{
    public async Task HandleAsync(UpdateMenuItemCommand command, CancellationToken ct = default)
    {
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == command.Id, ct)
                   ?? throw new DomainRuleException("菜单项不存在或已被删除。");
        item.Update(command.Title, command.LinkType, command.LinkTarget,
            command.Icon, command.DisplayOrder, command.Published, command.ShowExpanded, command.Permission);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：删除菜单项（连同全部子孙）。</summary>
public sealed record DeleteMenuItemCommand(Guid MenuId, Guid Id) : ICommand;

public sealed class DeleteMenuItemHandler(IMenuDbContext db) : ICommandHandler<DeleteMenuItemCommand>
{
    public async Task HandleAsync(DeleteMenuItemCommand command, CancellationToken ct = default)
    {
        var items = await db.Items.AsNoTracking()
            .Where(i => i.MenuId == command.MenuId)
            .Select(i => new { i.Id, i.ParentItemId })
            .ToListAsync(ct);
        var all = items.Select(r => (r.Id, r.ParentItemId)).ToList();

        var doomed = CollectSubtree(all, command.Id);
        if (doomed.Count == 0) return;

        await db.Items.Where(i => doomed.Contains(i.Id)).ExecuteDeleteAsync(ct);
    }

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
}

/// <summary>命令：菜单项同级上下移动（direction：-1 上移 / 1 下移）。返回是否发生移动。</summary>
public sealed record MoveMenuItemCommand(Guid MenuId, Guid Id, int Direction) : ICommand<bool>;

public sealed class MoveMenuItemHandler(IMenuDbContext db) : ICommandHandler<MoveMenuItemCommand, bool>
{
    public async Task<bool> HandleAsync(MoveMenuItemCommand command, CancellationToken ct = default)
    {
        var self = await db.Items.FirstOrDefaultAsync(i => i.Id == command.Id && i.MenuId == command.MenuId, ct);
        if (self is null) return false;

        var siblings = await db.Items
            .Where(i => i.MenuId == command.MenuId && i.ParentItemId == self.ParentItemId)
            .OrderBy(i => i.DisplayOrder)
            .ThenBy(i => i.CreatedAtUtc)
            .ToListAsync(ct);

        var index = siblings.FindIndex(s => s.Id == command.Id);
        var targetIndex = index + (command.Direction < 0 ? -1 : 1);
        if (targetIndex < 0 || targetIndex >= siblings.Count) return false;

        var other = siblings[targetIndex];
        var selfOrder = self.DisplayOrder;
        self.SetDisplayOrder(other.DisplayOrder);
        other.SetDisplayOrder(selfOrder);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
