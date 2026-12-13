using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;

namespace Platform.Identity.Application;

/// <summary>命令：创建组织机构。</summary>
public sealed record CreateOrganizationCommand(
    Guid? ParentId,
    string Code,
    string Name,
    string? Description,
    int SortOrder = 0) : ICommand<OrganizationUnit>;

/// <summary>创建组织机构处理器。</summary>
public sealed class CreateOrganizationHandler(IIdentityDbContext db)
    : ICommandHandler<CreateOrganizationCommand, OrganizationUnit>
{
    public async Task<OrganizationUnit> HandleAsync(CreateOrganizationCommand command, CancellationToken ct = default)
    {
        var entity = OrganizationUnit.Create(
            command.ParentId, command.Code, command.Name, command.Description, command.SortOrder);

        if (await db.OrganizationUnits.AsNoTracking().AnyAsync(o => o.Code == entity.Code, ct))
            throw new DomainRuleException($"组织编码「{entity.Code}」已存在。");
        if (command.ParentId.HasValue && !await db.OrganizationUnits.AsNoTracking().AnyAsync(o => o.Id == command.ParentId.Value, ct))
            throw new DomainRuleException("上级组织不存在。");

        db.OrganizationUnits.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }
}

/// <summary>命令：更新组织机构。</summary>
public sealed record UpdateOrganizationCommand(
    Guid Id,
    Guid? ParentId,
    string Name,
    string? Description,
    int SortOrder = 0) : ICommand<OrganizationUnit>;

/// <summary>更新组织机构处理器（含防循环层级校验）。</summary>
public sealed class UpdateOrganizationHandler(IIdentityDbContext db)
    : ICommandHandler<UpdateOrganizationCommand, OrganizationUnit>
{
    public async Task<OrganizationUnit> HandleAsync(UpdateOrganizationCommand command, CancellationToken ct = default)
    {
        var entity = await db.OrganizationUnits.FirstOrDefaultAsync(o => o.Id == command.Id, ct)
            ?? throw new DomainRuleException("组织不存在。");

        if (command.ParentId.HasValue)
        {
            var all = await db.OrganizationUnits.AsNoTracking().ToListAsync(ct);
            var cur = command.ParentId;
            while (cur.HasValue)
            {
                if (cur.Value == command.Id)
                    throw new DomainRuleException("不能将上级组织设为当前组织的子组织（防止循环层级）。");
                cur = all.FirstOrDefault(x => x.Id == cur.Value)?.ParentId;
            }
        }

        entity.Update(command.ParentId, command.Name, command.Description, command.SortOrder);
        await db.SaveChangesAsync(ct);
        return entity;
    }
}

/// <summary>命令：删除组织机构（无子部门时级联清理成员与部门权限）。</summary>
public sealed record DeleteOrganizationCommand(Guid Id) : ICommand;

/// <summary>删除组织机构处理器。</summary>
public sealed class DeleteOrganizationHandler(IIdentityDbContext db)
    : ICommandHandler<DeleteOrganizationCommand>
{
    public async Task HandleAsync(DeleteOrganizationCommand command, CancellationToken ct = default)
    {
        if (await db.OrganizationUnits.AsNoTracking().AnyAsync(o => o.ParentId == command.Id, ct))
            throw new DomainRuleException("该组织下存在子组织，请先删除或移走子组织。");

        await db.UserOrganizations.Where(u => u.OrganizationId == command.Id).ExecuteDeleteAsync(ct);
        await db.OrganizationPermissions.Where(p => p.OrganizationId == command.Id).ExecuteDeleteAsync(ct);
        await db.OrganizationUnits.Where(o => o.Id == command.Id).ExecuteDeleteAsync(ct);
    }
}

/// <summary>命令：添加或更新组织成员（含岗位与主部门切换）。</summary>
public sealed record AssignOrganizationMemberCommand(
    Guid OrganizationId,
    Guid UserId,
    string? Position,
    bool IsPrimary) : ICommand;

/// <summary>添加/更新组织成员处理器。</summary>
public sealed class AssignOrganizationMemberHandler(IIdentityDbContext db)
    : ICommandHandler<AssignOrganizationMemberCommand>
{
    public async Task HandleAsync(AssignOrganizationMemberCommand command, CancellationToken ct = default)
    {
        if (!await db.OrganizationUnits.AsNoTracking().AnyAsync(o => o.Id == command.OrganizationId, ct))
            throw new DomainRuleException("组织不存在。");
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == command.UserId, ct))
            throw new DomainRuleException("用户不存在。");

        if (command.IsPrimary)
        {
            var others = await db.UserOrganizations
                .Where(x => x.UserId == command.UserId && x.OrganizationId != command.OrganizationId && x.IsPrimary)
                .ToListAsync(ct);
            foreach (var o in others)
                o.ClearPrimary();
        }

        var existing = await db.UserOrganizations.FirstOrDefaultAsync(
            x => x.UserId == command.UserId && x.OrganizationId == command.OrganizationId, ct);
        if (existing is null)
            db.UserOrganizations.Add(UserOrganization.Create(command.UserId, command.OrganizationId, command.Position, command.IsPrimary));
        else
            existing.UpdateAssignment(command.Position, command.IsPrimary);

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：从组织中移除成员。</summary>
public sealed record RemoveOrganizationMemberCommand(Guid OrganizationId, Guid UserId) : ICommand;

/// <summary>移除组织成员处理器。</summary>
public sealed class RemoveOrganizationMemberHandler(IIdentityDbContext db)
    : ICommandHandler<RemoveOrganizationMemberCommand>
{
    public async Task HandleAsync(RemoveOrganizationMemberCommand command, CancellationToken ct = default)
    {
        await db.UserOrganizations
            .Where(x => x.OrganizationId == command.OrganizationId && x.UserId == command.UserId)
            .ExecuteDeleteAsync(ct);
    }
}

/// <summary>命令：替换组织被授予的权限集合。</summary>
public sealed record ReplaceOrganizationPermissionsCommand(Guid OrganizationId, string[] Permissions) : ICommand<string[]>;

/// <summary>替换组织权限处理器。</summary>
public sealed class ReplaceOrganizationPermissionsHandler(
    IIdentityDbContext db,
    IPermissionCatalog permissionCatalog)
    : ICommandHandler<ReplaceOrganizationPermissionsCommand, string[]>
{
    public async Task<string[]> HandleAsync(ReplaceOrganizationPermissionsCommand command, CancellationToken ct = default)
    {
        if (!await db.OrganizationUnits.AsNoTracking().AnyAsync(o => o.Id == command.OrganizationId, ct))
            throw new DomainRuleException("组织不存在。");

        var allowed = permissionCatalog.AllKeys;
        var next = (command.Permissions ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Where(p => allowed.Count == 0 || allowed.Contains(p, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var current = await db.OrganizationPermissions
            .Where(p => p.OrganizationId == command.OrganizationId)
            .ToListAsync(ct);
        foreach (var link in current.Where(c => !next.Contains(c.Permission, StringComparer.OrdinalIgnoreCase)).ToList())
            db.OrganizationPermissions.Remove(link);
        foreach (var perm in next.Where(p => current.All(c => !string.Equals(c.Permission, p, StringComparison.OrdinalIgnoreCase))))
            db.OrganizationPermissions.Add(OrganizationPermission.Create(command.OrganizationId, perm));

        await db.SaveChangesAsync(ct);
        return next;
    }
}
