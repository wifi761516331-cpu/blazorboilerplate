using Microsoft.EntityFrameworkCore;
using Platform.Settings.Domain;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Settings.Application;

/// <summary>命令：更新（或新增）一项设置。</summary>
public sealed record UpdateSettingCommand(string Key, string Value) : ICommand;

/// <summary>更新设置处理器：聚合语义（无变化幂等）+ 持久化成功后派发域事件。</summary>
public sealed class UpdateSettingHandler(IPlatformDbContext db, IDispatcher dispatcher)
    : ICommandHandler<UpdateSettingCommand>
{
    public async Task HandleAsync(UpdateSettingCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Key))
            throw new ArgumentException("设置键不能为空");

        var key = command.Key.Trim();
        var record = await db.Settings.FirstOrDefaultAsync(r => r.Key == key, ct);
        Setting entry;
        if (record is null)
        {
            entry = Setting.Create(key, command.Value);
            db.Settings.Add(new PlatformSetting
            {
                Key = entry.Id,
                Value = entry.Value,
                UpdatedAt = entry.UpdatedAt
            });
        }
        else
        {
            entry = Setting.Create(record.Key, record.Value);
            entry.ClearEvents();
            entry.UpdateValue(command.Value);
            record.Value = entry.Value;
            record.UpdatedAt = entry.UpdatedAt;
        }

        await db.SaveChangesAsync(ct);

        // 域事件在持久化成功后派发（扇出：缓存失效 / 后续审计等订阅者）
        await entry.DispatchAndClearAsync(dispatcher, ct);
    }
}
