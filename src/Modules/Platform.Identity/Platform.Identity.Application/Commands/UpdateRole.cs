using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace Platform.Identity.Application;

/// <summary>命令：编辑角色（描述 + 权限集；系统角色不可改名，由聚合管束）。</summary>
public sealed record UpdateRoleCommand(Guid Id, string Name, string Description, IReadOnlyList<string> Permissions) : ICommand;

/// <summary>编辑角色处理器（权限合法性校验读聚合目录：全部已加载模块 manifest 声明）。</summary>
public sealed class UpdateRoleHandler(IIdentityDbContext db, IDispatcher dispatcher, IPermissionCatalog catalog)
    : ICommandHandler<UpdateRoleCommand>
{
    public async Task HandleAsync(UpdateRoleCommand command, CancellationToken ct = default)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == command.Id, ct)
                   ?? throw new DomainRuleException("角色不存在");

        // 非系统角色改名时校验唯一性
        var normalizedName = command.Name.Trim();
        if (!role.IsSystem && !string.Equals(role.Name, normalizedName, StringComparison.Ordinal)
            && await db.Roles.AsNoTracking().AnyAsync(r => r.Name == normalizedName, ct))
            throw new DomainRuleException($"角色名已存在：{command.Name}");

        role.UpdateInfo(command.Name, command.Description);
        role.ReplacePermissions(command.Permissions, catalog.AllKeys);

        var current = await db.RolePermissions.Where(p => p.RoleId == role.Id).ToListAsync(ct);
        foreach (var p in current.Where(c => !role.Permissions.Contains(c.Permission)).ToList())
            db.RolePermissions.Remove(p);
        foreach (var perm in role.Permissions.Where(p => current.All(c => c.Permission != p)))
            db.RolePermissions.Add(RolePermission.Create(role.Id, perm));

        await db.SaveChangesAsync(ct);
        await role.DispatchAndClearAsync(dispatcher, ct);
    }
}
