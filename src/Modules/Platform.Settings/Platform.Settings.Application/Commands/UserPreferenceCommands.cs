using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Settings.Application;

/// <summary>查询：读取当前用户的指定作用域个人偏好值。</summary>
public sealed record GetUserPreferenceQuery(string Key) : IQuery<string?>;

/// <summary>读取用户个人偏好处理器。</summary>
public sealed class GetUserPreferenceHandler(IPlatformDbContext db)
    : IQueryHandler<GetUserPreferenceQuery, string?>
{
    public async Task<string?> HandleAsync(GetUserPreferenceQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.Key))
            return null;

        var existing = await db.Settings.AsNoTracking().FirstOrDefaultAsync(r => r.Key == query.Key, ct);
        return existing?.Value;
    }
}

/// <summary>命令：保存（新增或更新）当前用户的个人偏好项。</summary>
public sealed record SaveUserPreferenceCommand(string Key, string Value) : ICommand;

/// <summary>保存用户个人偏好处理器。</summary>
public sealed class SaveUserPreferenceHandler(IPlatformDbContext db)
    : ICommandHandler<SaveUserPreferenceCommand>
{
    public async Task HandleAsync(SaveUserPreferenceCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Key))
            throw new ArgumentException("偏好键不能为空");

        var record = await db.Settings.FirstOrDefaultAsync(r => r.Key == command.Key, ct);
        if (record is null)
        {
            db.Settings.Add(new PlatformSetting
            {
                Key = command.Key,
                Value = command.Value,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            record.Value = command.Value;
            record.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>命令：清除当前用户的指定作用域个人偏好。</summary>
public sealed record DeleteUserPreferenceCommand(string Key) : ICommand;

/// <summary>清除用户个人偏好处理器。</summary>
public sealed class DeleteUserPreferenceHandler(IPlatformDbContext db)
    : ICommandHandler<DeleteUserPreferenceCommand>
{
    public async Task HandleAsync(DeleteUserPreferenceCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Key))
            return;

        var record = await db.Settings.FirstOrDefaultAsync(r => r.Key == command.Key, ct);
        if (record is not null)
        {
            db.Settings.Remove(record);
            await db.SaveChangesAsync(ct);
        }
    }
}
