using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Application;

/// <summary>命令：删除角色（系统角色受保护）。</summary>
public sealed record DeleteRoleCommand(Guid Id) : ICommand;

/// <summary>删除角色处理器。</summary>
public sealed class DeleteRoleHandler(IIdentityDbContext db) : ICommandHandler<DeleteRoleCommand>
{
    public async Task HandleAsync(DeleteRoleCommand command, CancellationToken ct = default)
    {
        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == command.Id, ct)
                   ?? throw new DomainRuleException("角色不存在");

        if (role.IsSystem)
            throw new DomainRuleException("系统角色不可删除");

        await db.UserRoles.Where(r => r.RoleId == command.Id).ExecuteDeleteAsync(ct);
        await db.RolePermissions.Where(p => p.RoleId == command.Id).ExecuteDeleteAsync(ct);
        await db.Roles.Where(r => r.Id == command.Id).ExecuteDeleteAsync(ct);
    }
}
