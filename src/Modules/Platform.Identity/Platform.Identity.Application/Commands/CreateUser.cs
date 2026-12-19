using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>命令：创建用户。</summary>
public sealed record CreateUserCommand(string Email, string DisplayName, string Password, IReadOnlyList<Guid> RoleIds) : ICommand<Guid>;

/// <summary>查询身份模块当前热配置。</summary>
public sealed record GetIdentityConfigQuery : IQuery<IdentityConfigDto>;

public sealed class GetIdentityConfigHandler(ISettingsService settings)
    : IQueryHandler<GetIdentityConfigQuery, IdentityConfigDto>
{
    public async Task<IdentityConfigDto> HandleAsync(GetIdentityConfigQuery query, CancellationToken ct = default) =>
        new(await settings.GetIntAsync("identity.passwordMinLength", 6, 4, 64, ct));
}

/// <summary>创建用户处理器：邮箱唯一性校验 → 聚合创建 → 持久化 → 派发 UserCreated。</summary>
public sealed class CreateUserHandler(IIdentityDbContext db, IDispatcher dispatcher, ISettingsService settings)
    : ICommandHandler<CreateUserCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateUserCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Email) || !MailAddress.TryCreate(command.Email, out _))
            throw new DomainRuleException("邮箱格式无效");

        var minPasswordLength = await settings.GetIntAsync("identity.passwordMinLength", 6, 4, 64, ct);
        if (string.IsNullOrWhiteSpace(command.Password) || command.Password.Length < minPasswordLength)
            throw new DomainRuleException($"密码长度至少 {minPasswordLength} 位");

        var normalizedEmail = command.Email.Trim().ToLowerInvariant();
        if (await db.Users.AsNoTracking().AnyAsync(u => u.Email == normalizedEmail, ct))
            throw new DomainRuleException($"邮箱已被占用：{command.Email}");

        var distinctRoleIds = command.RoleIds.Distinct().ToList();
        if (distinctRoleIds.Count > 0)
        {
            var existingRoleIds = await db.Roles.AsNoTracking()
                .Where(r => distinctRoleIds.Contains(r.Id))
                .Select(r => r.Id)
                .ToListAsync(ct);
            var missing = distinctRoleIds.FirstOrDefault(id => !existingRoleIds.Contains(id));
            if (missing != Guid.Empty)
                throw new DomainRuleException($"角色不存在：{missing}");
        }

        var user = User.Create(command.Email, command.DisplayName, PasswordHasher.Hash(command.Password));
        user.ReplaceRoles(distinctRoleIds);

        db.Users.Add(user);
        foreach (var roleId in user.RoleIds)
            db.UserRoles.Add(UserRole.Create(user.Id, roleId));

        await db.SaveChangesAsync(ct);
        await user.DispatchAndClearAsync(dispatcher, ct);
        return user.Id;
    }
}
