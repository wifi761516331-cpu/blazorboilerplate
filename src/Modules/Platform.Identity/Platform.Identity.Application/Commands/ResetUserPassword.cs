using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Identity.Application;

/// <summary>命令：重置用户密码。</summary>
public sealed record ResetUserPasswordCommand(Guid Id, string NewPassword) : ICommand;

/// <summary>重置密码处理器。</summary>
public sealed class ResetUserPasswordHandler(IIdentityDbContext db, ISettingsService settings) : ICommandHandler<ResetUserPasswordCommand>
{
    public async Task HandleAsync(ResetUserPasswordCommand command, CancellationToken ct = default)
    {
        var minPasswordLength = await settings.GetIntAsync("identity.passwordMinLength", 6, 4, 64, ct);
        if (string.IsNullOrWhiteSpace(command.NewPassword) || command.NewPassword.Length < minPasswordLength)
            throw new DomainRuleException($"密码长度至少 {minPasswordLength} 位");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == command.Id, ct)
                   ?? throw new DomainRuleException("用户不存在");

        user.ResetPassword(PasswordHasher.Hash(command.NewPassword));
        await db.SaveChangesAsync(ct);
    }
}
