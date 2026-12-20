using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Menus.Application;
using Platform.Menus.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Menus.Controllers;

/// <summary>
/// 菜单管理 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。
/// 端点由 MenusApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧：ODataQuery + ODataQueryOptions；命令侧：CQRS Dispatcher 管线。
/// </summary>
[RequirePermission("Menus.Read")]
public sealed class MenusController(IDispatcher dispatcher) : PlatformControllerBase
{
    // ---------- 菜单集 ----------

    /// <summary>菜单列表（OData $filter/$orderby/$skip/$top 分页查询，含项数）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<MenuDto>>>> List(
        ODataQueryOptions<MenuDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<MenuDto>, PagedResult<MenuDto>>(new(odata), ct));

    /// <summary>按 ID 获取单个菜单集。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<MenuDto>>> Get(Guid id, CancellationToken ct)
    {
        var menu = await dispatcher.QueryAsync<GetMenuByIdQuery, MenuDto?>(new GetMenuByIdQuery(id), ct);
        return menu is null
            ? Fail<MenuDto>("菜单不存在或已被删除。", StatusCodes.Status404NotFound)
            : Success(menu);
    }

    /// <summary>创建菜单集。</summary>
    [HttpPost]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult<object>>> Create([FromBody] CreateInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateMenuCommand, Guid>(new CreateMenuCommand(
            input.SystemName, input.Title, input.Template, input.Published, input.DisplayOrder), ct);
        return Success<object>(new { id });
    }

    /// <summary>更新菜单集（标题 / 模板 / 启停 / 排序）。</summary>
    [HttpPut]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult>> Update(Guid id, [FromBody] UpdateInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new UpdateMenuCommand(id, input.Title, input.Template,
            input.Published, input.DisplayOrder), ct);
        return Success();
    }

    /// <summary>删除菜单集（系统菜单不可删，连同全部菜单项）。</summary>
    [HttpDelete]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync(new DeleteMenuCommand(id), ct);
        return Success();
    }

    // ---------- 菜单项 ----------

    /// <summary>某菜单的全部菜单项（前端组树）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<IReadOnlyList<MenuItemDto>>>> ListItems(Guid menuId, CancellationToken ct)
    {
        var items = await dispatcher.QueryAsync<ListMenuItemsQuery, IReadOnlyList<MenuItemDto>>(
            new ListMenuItemsQuery(menuId), ct);
        return Success(items);
    }

    /// <summary>创建菜单项（自动排到同级末尾）。</summary>
    [HttpPost]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult<object>>> CreateItem(Guid menuId, [FromBody] CreateItemInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateMenuItemCommand, Guid>(new CreateMenuItemCommand(
            menuId, input.ParentItemId, input.Title, (MenuItemLinkType)input.LinkType,
            input.LinkTarget ?? "", input.Icon ?? "", input.Published, input.ShowExpanded, input.Permission ?? ""), ct);
        return Success<object>(new { id });
    }

    /// <summary>更新菜单项。</summary>
    [HttpPut]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult>> UpdateItem(Guid menuId, Guid id, [FromBody] UpdateItemInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new UpdateMenuItemCommand(id, input.Title,
            (MenuItemLinkType)input.LinkType, input.LinkTarget ?? "", input.Icon ?? "",
            input.DisplayOrder, input.Published, input.ShowExpanded, input.Permission ?? ""), ct);
        return Success();
    }

    /// <summary>删除菜单项（连同全部子孙）。</summary>
    [HttpDelete]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult>> DeleteItem(Guid menuId, Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync(new DeleteMenuItemCommand(menuId, id), ct);
        return Success();
    }

    /// <summary>菜单项同级上下移动（direction：-1 上移 / 1 下移）。</summary>
    [HttpPost]
    [RequirePermission("Menus.Manage")]
    public async Task<ActionResult<ApiResult>> MoveItem(Guid menuId, Guid id, [FromBody] MoveInput input, CancellationToken ct)
    {
        var moved = await dispatcher.SendAsync<MoveMenuItemCommand, bool>(
            new MoveMenuItemCommand(menuId, id, input.Direction), ct);
        return moved ? Success() : Fail("已到同级边界，无法继续移动。");
    }

    // ---------- 输入模型 ----------

    public sealed record CreateInput(string SystemName, string Title, string Template,
        bool Published, int DisplayOrder);
    public sealed record UpdateInput(string Title, string Template, bool Published, int DisplayOrder);
    public sealed record CreateItemInput(Guid? ParentItemId, string Title, int LinkType,
        string? LinkTarget, string? Icon, bool Published, bool ShowExpanded, string? Permission = null);
    public sealed record UpdateItemInput(string Title, int LinkType, string? LinkTarget,
        string? Icon, int DisplayOrder, bool Published, bool ShowExpanded, string? Permission = null);
    public sealed record MoveInput(int Direction);
}
