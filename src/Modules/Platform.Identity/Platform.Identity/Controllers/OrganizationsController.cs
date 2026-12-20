using Microsoft.AspNetCore.Mvc;
using Platform.Identity.Application;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Controllers;

/// <summary>
/// 组织机构管理 API（纯薄 HTTP 适配器，仅注入 IDispatcher，全链路声明式 RBAC）：
/// - GET    /api/organizations                          组织列表（含成员数）
/// - POST   /api/organizations                          创建组织 [Identity.Organizations.Create]
/// - PUT    /api/organizations/{id}                     编辑组织 [Identity.Organizations.Update]
/// - DELETE /api/organizations/{id}                     删除组织 [Identity.Organizations.Delete]
/// - GET    /api/organizations/{id}/members             查看部门成员 [Identity.Organizations.Read]
/// - POST   /api/organizations/{id}/members             添加/更新成员（含岗位 Position 与主部门 IsPrimary）[Identity.Organizations.AssignMembers]
/// - DELETE /api/organizations/{id}/members/{userId}    移除成员 [Identity.Organizations.AssignMembers]
/// - GET    /api/organizations/{id}/permissions         查看部门权限 [Identity.Organizations.Read]
/// - PUT    /api/organizations/{id}/permissions         分配部门权限 [Identity.Organizations.AssignPermissions]
/// - GET    /api/organizations/users-lookup             成员选择下拉用户列表 [Identity.Organizations.AssignMembers]
/// </summary>
[ApiController]
[Route("api/organizations")]
public sealed class OrganizationsController(IDispatcher dispatcher) : PlatformControllerBase
{
    public sealed record CreateOrgInput(Guid? ParentId, string Code, string Name, string? Description, int SortOrder = 0);
    public sealed record UpdateOrgInput(Guid? ParentId, string Name, string? Description, int SortOrder = 0);
    public sealed record AssignMemberInput(Guid UserId, string? Position, bool IsPrimary);
    public sealed record AssignPermissionsInput(string[]? Permissions);

    [HttpGet]
    [RequirePermission("Identity.Organizations.Read")]
    public async Task<ActionResult<ApiResult<IReadOnlyList<OrganizationListItem>>>> List(CancellationToken ct)
    {
        var list = await dispatcher.QueryAsync<ListOrganizationsQuery, IReadOnlyList<OrganizationListItem>>(
            new ListOrganizationsQuery(), ct);
        return Success(list);
    }

    [HttpPost]
    [RequirePermission("Identity.Organizations.Create")]
    public async Task<ActionResult<ApiResult<OrganizationUnit>>> Create([FromBody] CreateOrgInput input, CancellationToken ct)
    {
        var entity = await dispatcher.SendAsync<CreateOrganizationCommand, OrganizationUnit>(
            new CreateOrganizationCommand(input.ParentId, input.Code, input.Name, input.Description, input.SortOrder), ct);
        return Success(entity);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("Identity.Organizations.Update")]
    public async Task<ActionResult<ApiResult<OrganizationUnit>>> Update(Guid id, [FromBody] UpdateOrgInput input, CancellationToken ct)
    {
        var entity = await dispatcher.SendAsync<UpdateOrganizationCommand, OrganizationUnit>(
            new UpdateOrganizationCommand(id, input.ParentId, input.Name, input.Description, input.SortOrder), ct);
        return Success(entity);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("Identity.Organizations.Delete")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync(new DeleteOrganizationCommand(id), ct);
        return Success();
    }

    [HttpGet("{id:guid}/members")]
    [RequirePermission("Identity.Organizations.Read")]
    public async Task<ActionResult<ApiResult<IReadOnlyList<OrganizationMemberRow>>>> Members(Guid id, CancellationToken ct)
    {
        var result = await dispatcher.QueryAsync<ListOrganizationMembersQuery, IReadOnlyList<OrganizationMemberRow>>(
            new ListOrganizationMembersQuery(id), ct);
        return Success(result);
    }

    [HttpPost("{id:guid}/members")]
    [RequirePermission("Identity.Organizations.AssignMembers")]
    public async Task<ActionResult<ApiResult>> AssignMember(Guid id, [FromBody] AssignMemberInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(
            new AssignOrganizationMemberCommand(id, input.UserId, input.Position, input.IsPrimary), ct);
        return Success();
    }

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    [RequirePermission("Identity.Organizations.AssignMembers")]
    public async Task<ActionResult<ApiResult>> RemoveMember(Guid id, Guid userId, CancellationToken ct)
    {
        await dispatcher.SendAsync(new RemoveOrganizationMemberCommand(id, userId), ct);
        return Success();
    }

    [HttpGet("{id:guid}/permissions")]
    [RequirePermission("Identity.Organizations.Read")]
    public async Task<ActionResult<ApiResult<string[]>>> GetPermissions(Guid id, CancellationToken ct)
    {
        var perms = await dispatcher.QueryAsync<GetOrganizationPermissionsQuery, string[]>(
            new GetOrganizationPermissionsQuery(id), ct);
        return Success(perms);
    }

    [HttpPut("{id:guid}/permissions")]
    [RequirePermission("Identity.Organizations.AssignPermissions")]
    public async Task<ActionResult<ApiResult<string[]>>> ReplacePermissions(Guid id, [FromBody] AssignPermissionsInput input, CancellationToken ct)
    {
        var next = await dispatcher.SendAsync<ReplaceOrganizationPermissionsCommand, string[]>(
            new ReplaceOrganizationPermissionsCommand(id, input.Permissions ?? []), ct);
        return Success(next);
    }

    [HttpGet("users-lookup")]
    [RequirePermission("Identity.Organizations.AssignMembers")]
    public async Task<ActionResult<ApiResult<IReadOnlyList<OrganizationUserLookupItem>>>> UsersLookup(CancellationToken ct)
    {
        var users = await dispatcher.QueryAsync<LookupOrganizationUsersQuery, IReadOnlyList<OrganizationUserLookupItem>>(
            new LookupOrganizationUsersQuery(), ct);
        return Success(users);
    }
}
