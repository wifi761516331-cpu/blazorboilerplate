using Mapster;
using Microsoft.EntityFrameworkCore;
using Platform.Menus.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Menus.Application;

public static class MenuProjection
{
    public static readonly TypeAdapterConfig Config = BuildConfig();

    private static TypeAdapterConfig BuildConfig()
    {
        var config = new TypeAdapterConfig();
        config.NewConfig<Menu, MenuDto>()
            .Map(dest => dest.ItemCount, src => src.Items.Count);
        return config;
    }
}

/// <summary>菜单列表 OData 分页查询处理器。</summary>
public sealed class QueryMenusHandler(IMenuDbContext db)
    : IQueryHandler<ODataQuery<MenuDto>, PagedResult<MenuDto>>
{
    public Task<PagedResult<MenuDto>> HandleAsync(ODataQuery<MenuDto> query, CancellationToken ct = default) =>
        db.Menus.AsNoTracking()
            .OrderBy(m => m.DisplayOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .ProjectToType<MenuDto>(MenuProjection.Config)
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>查询：按 ID 获取单个菜单集。</summary>
public sealed record GetMenuByIdQuery(Guid Id) : IQuery<MenuDto?>;

public sealed class GetMenuByIdHandler(IMenuDbContext db) : IQueryHandler<GetMenuByIdQuery, MenuDto?>
{
    public Task<MenuDto?> HandleAsync(GetMenuByIdQuery query, CancellationToken ct = default) =>
        db.Menus.AsNoTracking()
            .Where(m => m.Id == query.Id)
            .ProjectToType<MenuDto>(MenuProjection.Config)
            .FirstOrDefaultAsync(ct);
}

/// <summary>查询：某菜单的全部菜单项（前端组树）。</summary>
public sealed record ListMenuItemsQuery(Guid MenuId) : IQuery<IReadOnlyList<MenuItemDto>>;

public sealed class ListMenuItemsHandler(IMenuDbContext db) : IQueryHandler<ListMenuItemsQuery, IReadOnlyList<MenuItemDto>>
{
    public async Task<IReadOnlyList<MenuItemDto>> HandleAsync(ListMenuItemsQuery query, CancellationToken ct = default) =>
        await db.Items.AsNoTracking()
            .Where(i => i.MenuId == query.MenuId)
            .OrderBy(i => i.DisplayOrder)
            .ProjectToType<MenuItemDto>(MenuProjection.Config)
            .ToListAsync(ct);
}

/// <summary>查询：按菜单系统名获取侧边栏菜单项列表（菜单不存在或未发布时返回 null；includeButtons=true 时保留按钮级权限节点供权限树使用）。</summary>
public sealed record GetMenuSidebarQuery(string SystemName, bool IncludeButtons = false) : IQuery<IReadOnlyList<SidebarMenuItemDto>?>;

public sealed class GetMenuSidebarHandler(IMenuDbContext db) : IQueryHandler<GetMenuSidebarQuery, IReadOnlyList<SidebarMenuItemDto>?>
{
    public async Task<IReadOnlyList<SidebarMenuItemDto>?> HandleAsync(GetMenuSidebarQuery query, CancellationToken ct = default)
    {
        var menu = await db.Menus.AsNoTracking()
            .FirstOrDefaultAsync(m => m.SystemName == query.SystemName, ct);
        if (menu is null || !menu.Published)
            return null;

        var itemsQuery = db.Items.AsNoTracking().Where(i => i.MenuId == menu.Id);
        if (!query.IncludeButtons)
            itemsQuery = itemsQuery.Where(i => i.LinkType != MenuItemLinkType.Button);

        return await itemsQuery
            .OrderBy(i => i.DisplayOrder)
            .ProjectToType<SidebarMenuItemDto>(MenuProjection.Config)
            .ToListAsync(ct);
    }
}
