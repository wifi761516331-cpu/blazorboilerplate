using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>命令：删除用户。</summary>
public sealed record DeleteUserCommand(Guid Id) : ICommand;

/// <summary>删除用户处理器：初始管理员受保护。</summary>
public sealed class DeleteUserHandler(IIdentityDbContext db, IPlatformDbContext platformDb) : ICommandHandler<DeleteUserCommand>
{
    public async Task HandleAsync(DeleteUserCommand command, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == command.Id, ct)
                   ?? throw new DomainRuleException("用户不存在");

        var adminEmail = await platformDb.Settings.AsNoTracking()
            .Where(s => s.Key == "Platform.AdminEmail")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct) ?? "admin@local";
        if (string.Equals(user.Email, adminEmail, StringComparison.OrdinalIgnoreCase))
            throw new DomainRuleException("初始管理员不可删除");

        await db.UserRoles.Where(r => r.UserId == command.Id).ExecuteDeleteAsync(ct);
        await db.UserOrganizations.Where(r => r.UserId == command.Id).ExecuteDeleteAsync(ct);
        await db.UserProfiles.Where(r => r.UserId == command.Id).ExecuteDeleteAsync(ct);
        await db.Users.Where(u => u.Id == command.Id).ExecuteDeleteAsync(ct);
    }
}
