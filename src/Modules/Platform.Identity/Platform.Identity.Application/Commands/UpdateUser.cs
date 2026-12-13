using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>命令：编辑用户（基本信息 + 角色分配）。</summary>
public sealed record UpdateUserCommand(Guid Id, string DisplayName, bool IsActive, IReadOnlyList<Guid> RoleIds) : ICommand;

/// <summary>编辑用户处理器：保护初始管理员不可禁用。</summary>
public sealed class UpdateUserHandler(IIdentityDbContext db, IPlatformDbContext platformDb) : ICommandHandler<UpdateUserCommand>
{
    public async Task HandleAsync(UpdateUserCommand command, CancellationToken ct = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == command.Id, ct)
                   ?? throw new DomainRuleException("用户不存在");

        var distinctRoleIds = command.RoleIds.Distinct().ToList();
        var roles = distinctRoleIds.Count > 0
            ? await db.Roles.AsNoTracking()
                .Where(r => distinctRoleIds.Contains(r.Id))
                .Select(r => new { r.Id, r.Name })
                .ToListAsync(ct)
            : [];
        var missing = distinctRoleIds.FirstOrDefault(id => roles.All(r => r.Id != id));
        if (missing != Guid.Empty)
            throw new DomainRuleException($"角色不存在：{missing}");

        var adminEmail = await platformDb.Settings.AsNoTracking()
            .Where(s => s.Key == "Platform.AdminEmail")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct) ?? "admin@local";
        if (string.Equals(user.Email, adminEmail, StringComparison.OrdinalIgnoreCase))
        {
            if (!command.IsActive)
                throw new DomainRuleException("初始管理员不可禁用");

            if (!roles.Any(r => string.Equals(r.Name, "Administrators", StringComparison.OrdinalIgnoreCase)))
                throw new DomainRuleException("初始管理员必须保留 Administrators 角色");
        }

        user.Update(command.DisplayName, command.IsActive);
        user.ReplaceRoles(distinctRoleIds);

        var current = await db.UserRoles.Where(r => r.UserId == user.Id).ToListAsync(ct);
        foreach (var link in current.Where(l => !user.RoleIds.Contains(l.RoleId)).ToList())
            db.UserRoles.Remove(link);
        foreach (var roleId in user.RoleIds.Where(id => current.All(l => l.RoleId != id)))
            db.UserRoles.Add(UserRole.Create(user.Id, roleId));

        await db.SaveChangesAsync(ct);
    }
}
