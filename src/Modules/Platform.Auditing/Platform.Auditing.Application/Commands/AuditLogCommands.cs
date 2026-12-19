using Microsoft.EntityFrameworkCore;
using Platform.Auditing.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Application;

/// <summary>记录审计事件命令。</summary>
public sealed record RecordAuditLogCommand(
    string Action, string Entity, string Actor, string Detail,
    string? EntityId = null, string? Ip = null) : ICommand<Guid>;

public sealed class RecordAuditLogHandler(IAuditDbContext db, ISettingsService settings) : ICommandHandler<RecordAuditLogCommand, Guid>
{
    public async Task<Guid> HandleAsync(RecordAuditLogCommand command, CancellationToken ct = default)
    {
        if (!await settings.GetBoolAsync("auditing.enabled", true, ct))
            return Guid.Empty;

        var entry = AuditLog.Create(
            command.Action, command.Entity, command.Actor, command.Detail,
            command.EntityId, command.Ip);
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }
}

/// <summary>清理保留期之前的审计日志命令（返回删除条数；未传正数时热读取 auditing.retentionDays）。</summary>
public sealed record ClearAuditLogsCommand(int RetentionDays) : ICommand<int>;

public sealed class ClearAuditLogsHandler(IAuditDbContext db, ISettingsService settings) : ICommandHandler<ClearAuditLogsCommand, int>
{
    public async Task<int> HandleAsync(ClearAuditLogsCommand command, CancellationToken ct = default)
    {
        var days = command.RetentionDays > 0
            ? command.RetentionDays
            : await settings.GetIntAsync("auditing.retentionDays", 90, 1, 3650, ct);
        var threshold = DateTime.UtcNow.AddDays(-days);
        return await db.AuditLogs.Where(r => r.CreatedAtUtc < threshold).ExecuteDeleteAsync(ct);
    }
}
