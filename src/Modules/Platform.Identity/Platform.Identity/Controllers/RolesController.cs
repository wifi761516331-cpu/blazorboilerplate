using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Platform.Identity.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Controllers;

/// <summary>
/// 角色与权限 API（纯薄 HTTP 适配器，仅注入 IDispatcher）。查询侧走 ODataQuery + ODataQueryOptions；命令侧走 CQRS 管线。
/// 端点由 IdentityApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）。
/// 另提供权限目录（GET api/permissions）供前端权限矩阵渲染。
/// </summary>
[RequirePermission("Identity.Roles.Read")]
public sealed class RolesController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>角色列表（OData $filter/$orderby/$skip/$top 分页查询）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<RoleDto>>>> List(
        ODataQueryOptions<RoleDto> odata,
        CancellationToken ct = default) =>
        SuccessPage(await dispatcher.QueryAsync<ODataQuery<RoleDto>, PagedResult<RoleDto>>(new(odata), ct));

    /// <summary>创建角色。</summary>
    [HttpPost]
    [RequirePermission("Identity.Roles.Create")]
    public async Task<ActionResult<ApiResult<object>>> Create([FromBody] CreateRoleInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateRoleCommand, Guid>(
            new CreateRoleCommand(input.Name, input.Description, input.Permissions ?? []), ct);
        return Success<object>(new { id });
    }

    /// <summary>编辑角色（描述 + 权限集）。</summary>
    [HttpPut]
    [RequirePermission("Identity.Roles.Update")]
    public async Task<ActionResult<ApiResult>> Update(Guid id, [FromBody] UpdateRoleInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(
            new UpdateRoleCommand(id, input.Name, input.Description, input.Permissions ?? []), ct);
        return Success();
    }

    /// <summary>删除角色（系统角色受保护）。</summary>
    [HttpDelete]
    [RequirePermission("Identity.Roles.Delete")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync(new DeleteRoleCommand(id), ct);
        return Success();
    }

    public sealed record CreateRoleInput(string Name, string Description, string[]? Permissions);

    public sealed record UpdateRoleInput(string Name, string Description, string[]? Permissions);
}

/// <summary>
/// 权限目录 API（权限矩阵数据源，纯薄 HTTP 适配器，经 CQRS 查询 IPermissionCatalog）。
/// </summary>
[RequirePermission]
public sealed class PermissionsController(IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>全部权限点（分组按模块显示名聚合，模块 displayOrder 决定组顺序）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PermissionCatalogResult>>> List(CancellationToken ct)
    {
        var result = await dispatcher.QueryAsync<ListPermissionsQuery, PermissionCatalogResult>(
            new ListPermissionsQuery(), ct);
        return Success(result);
    }
}
