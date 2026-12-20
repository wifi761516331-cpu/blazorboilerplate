using Mapster;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Application;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Controllers;

/// <summary>
/// 用户管理 API（MVC 控制器风格）。
/// 端点由 IdentityApiRouteProvider 用 MapControllerRoute 注册（全约定路由，无 [ApiController]/[Route]）；
/// 查询侧：直连只读 DbContext + ODataQueryOptions；命令侧：CQRS Dispatcher 管线（聚合校验 → 持久化 → 域事件）。
/// </summary>
[RequirePermission("Identity.Users.Read")]
public sealed class UsersController(IIdentityDbContext db, IDispatcher dispatcher) : PlatformControllerBase
{
    /// <summary>获取身份模块当前热配置（如密码最小长度）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<IdentityConfigDto>>> Config(CancellationToken ct = default) =>
        Success(await dispatcher.QueryAsync<GetIdentityConfigQuery, IdentityConfigDto>(new(), ct));

    /// <summary>用户列表（OData $filter/$orderby/$skip/$top 分页查询）。</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<PagedResult<UserDto>>>> List(
        ODataQueryOptions<UserDto> odata,
        CancellationToken ct = default)
    {
        var paged = await db.Users.AsNoTracking()
            .OrderByDescending(u => u.CreatedAtUtc)
            .ProjectToType<UserDto>(IdentityProjections.Config)
            .ToODataPagedResultAsync(odata, ct: ct);

        if (paged.Items.Count > 0)
        {
            var userIds = paged.Items.Select(u => u.Id).ToArray();
            var avatars = await db.UserProfiles.AsNoTracking()
                .Where(p => userIds.Contains(p.UserId) && !string.IsNullOrEmpty(p.AvatarUrl))
                .ToDictionaryAsync(p => p.UserId, p => p.AvatarUrl, ct);
            foreach (var item in paged.Items)
            {
                if (avatars.TryGetValue(item.Id, out var avatar))
                    item.AvatarUrl = avatar;
            }
        }

        return SuccessPage(paged);
    }

    /// <summary>创建用户。</summary>
    [HttpPost]
    [RequirePermission("Identity.Users.Create")]
    public async Task<ActionResult<ApiResult<object>>> Create([FromBody] CreateUserInput input, CancellationToken ct)
    {
        var id = await dispatcher.SendAsync<CreateUserCommand, Guid>(new CreateUserCommand(
            input.Email, input.DisplayName, input.Password, input.Roles ?? []), ct);
        return Success<object>(new { id });
    }

    /// <summary>编辑用户（基本信息 + 角色分配）。</summary>
    [HttpPut]
    [RequirePermission("Identity.Users.Update")]
    public async Task<ActionResult<ApiResult>> Update(Guid id, [FromBody] UpdateUserInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new UpdateUserCommand(id, input.DisplayName, input.IsActive, input.Roles ?? []), ct);
        return Success();
    }

    /// <summary>重置密码。</summary>
    [HttpPut]
    [RequirePermission("Identity.Users.Update")]
    public async Task<ActionResult<ApiResult>> ResetPassword(Guid id, [FromBody] ResetPasswordInput input, CancellationToken ct)
    {
        await dispatcher.SendAsync(new ResetUserPasswordCommand(id, input.Password), ct);
        return Success();
    }

    /// <summary>删除用户（初始管理员受保护）。</summary>
    [HttpDelete]
    [RequirePermission("Identity.Users.Delete")]
    public async Task<ActionResult<ApiResult>> Delete(Guid id, CancellationToken ct)
    {
        await dispatcher.SendAsync(new DeleteUserCommand(id), ct);
        return Success();
    }

    public sealed record CreateUserInput(string Email, string DisplayName, string Password, Guid[]? Roles);

    public sealed record UpdateUserInput(string DisplayName, bool IsActive, Guid[]? Roles);

    public sealed record ResetPasswordInput(string Password);
}
