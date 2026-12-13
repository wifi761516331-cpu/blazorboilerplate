using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace Platform.Identity.Application;

/// <summary>命令：创建角色。</summary>
public sealed record CreateRoleCommand(string Name, string Description, IReadOnlyList<string> Permissions) : ICommand<Guid>;

/// <summary>创建角色处理器：角色名唯一 + 权限点必须全部在聚合目录内。</summary>
public sealed class CreateRoleHandler(IIdentityDbContext db, IDispatcher dispatcher, IPermissionCatalog catalog)
    : ICommandHandler<CreateRoleCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateRoleCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
            throw new DomainRuleException("角色名不能为空");

        var normalizedName = command.Name.Trim();
        if (await db.Roles.AsNoTracking().AnyAsync(r => r.Name == normalizedName, ct))
            throw new DomainRuleException($"角色名已存在：{command.Name}");

        var invalid = command.Permissions
            .Where(p => !catalog.AllKeys.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (invalid.Count > 0)
            throw new DomainRuleException($"未知权限点：{string.Join(", ", invalid)}");

        var role = Role.Create(command.Name, command.Description, command.Permissions);
        db.Roles.Add(role);
        foreach (var perm in role.Permissions)
            db.RolePermissions.Add(RolePermission.Create(role.Id, perm));

        await db.SaveChangesAsync(ct);
        await role.DispatchAndClearAsync(dispatcher, ct);
        return role.Id;
    }
}
