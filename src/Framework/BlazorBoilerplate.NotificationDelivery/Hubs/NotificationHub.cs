using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BlazorBoilerplate.NotificationDelivery;

/// <summary>
/// 实时通知 Hub（宿主 API 侧，受 JWT Bearer 保护）。
/// 连接建立时按登录用户的 Claim 加入 SignalR 组，供 SignalRChannel 按目标精确投递：
///   - 用户组 "user:{id}" 与 "user:{email}"（两个都加，发布方用任一标识均可命中）
///   - 角色组 "role:{roleName}"
/// 全体推送走 Clients.All，无需分组。断线由 SignalR 自动清理组成员。
/// </summary>
[Authorize]
public sealed class NotificationHub : Hub
{
    public const string UserGroupPrefix = "user:";
    public const string RoleGroupPrefix = "role:";

    public override async Task OnConnectedAsync()
    {
        var user = Context.User;
        if (user?.Identity?.IsAuthenticated == true)
        {
            // 用户标识：NameIdentifier(sub) 与 Email 都建组，兼容发布方用 Id 或邮箱指定目标
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            var email = user.FindFirstValue(ClaimTypes.Email);
            if (!string.IsNullOrWhiteSpace(userId))
                await Groups.AddToGroupAsync(Context.ConnectionId, UserGroupPrefix + userId);
            if (!string.IsNullOrWhiteSpace(email))
                await Groups.AddToGroupAsync(Context.ConnectionId, UserGroupPrefix + email);

            // 角色组
            foreach (var role in user.FindAll(ClaimTypes.Role).Select(c => c.Value)
                         .Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal))
                await Groups.AddToGroupAsync(Context.ConnectionId, RoleGroupPrefix + role);
        }
        await base.OnConnectedAsync();
    }
}
