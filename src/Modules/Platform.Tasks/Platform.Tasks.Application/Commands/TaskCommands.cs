using Cronos;
using Microsoft.EntityFrameworkCore;
using Platform.Tasks.Domain;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Application;

/// <summary>创建任务命令。</summary>
public sealed record CreateTaskCommand(
    string Name,
    string JobName,
    string Cron,
    bool Enabled = true,
    string? Description = null,
    string? Payload = null,
    int TimeoutSeconds = 60,
    int MaxRetries = 0,
    bool DisallowConcurrent = true) : ICommand<Guid>;

public sealed class CreateTaskHandler(ITaskDbContext db, ITaskJobRegistry jobs, ISettingsService settings)
    : ICommandHandler<CreateTaskCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateTaskCommand command, CancellationToken ct = default)
    {
        if (!jobs.Exists(command.JobName))
            throw new DomainRuleException($"作业类型「{command.JobName}」未注册。");
        var timeoutSeconds = command.TimeoutSeconds > 0
            ? command.TimeoutSeconds
            : settings.GetInt("tasks.defaultTimeoutSeconds", 60, 5, 3600);
        // 先经聚合 Create 校验（非法 Cron → DomainRuleException → 409），再计算下次执行时间
        var task = TaskDefinition.Create(
            command.Name,
            command.JobName,
            command.Cron,
            command.Enabled,
            description: command.Description,
            payload: command.Payload,
            timeoutSeconds: timeoutSeconds,
            maxRetries: command.MaxRetries,
            disallowConcurrent: command.DisallowConcurrent);
        if (task.Enabled)
            task.Enable(CronExtensions.NextOccurrence(task.Cron));
        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task.Id;
    }
}

/// <summary>编辑任务命令（名称 / Cron / 描述 / 参数 / 执行策略；作业类型不可变）。</summary>
public sealed record UpdateTaskCommand(
    Guid Id,
    string Name,
    string Cron,
    string? Description = null,
    string? Payload = null,
    int TimeoutSeconds = 60,
    int MaxRetries = 0,
    bool DisallowConcurrent = true) : ICommand;

public sealed class UpdateTaskHandler(ITaskDbContext db) : ICommandHandler<UpdateTaskCommand>
{
    public async Task HandleAsync(UpdateTaskCommand command, CancellationToken ct = default)
    {
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == command.Id, ct)
            ?? throw new DomainRuleException("任务不存在或已被删除。");
        task.Update(
            command.Name,
            command.Cron,
            command.Description,
            command.Payload,
            command.TimeoutSeconds,
            command.MaxRetries,
            command.DisallowConcurrent);
        if (task.Enabled)
            task.Enable(CronExtensions.NextOccurrence(task.Cron));
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>启停任务命令。</summary>
public sealed record ToggleTaskCommand(Guid Id, bool Enabled) : ICommand;

public sealed class ToggleTaskHandler(ITaskDbContext db) : ICommandHandler<ToggleTaskCommand>
{
    public async Task HandleAsync(ToggleTaskCommand command, CancellationToken ct = default)
    {
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == command.Id, ct)
            ?? throw new DomainRuleException("任务不存在或已被删除。");
        if (command.Enabled)
            task.Enable(CronExtensions.NextOccurrence(task.Cron));
        else
            task.Disable();
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>手动立即执行任务命令（返回执行历史 Id；内部可能执行耗时作业或独立写库，故不包外层事务防自死锁）。</summary>
public sealed record RunTaskNowCommand(Guid Id) : ICommand<Guid>, INonTransactionalCommand;

public sealed class RunTaskNowHandler(ITaskDbContext db, TaskExecutionService execution)
    : ICommandHandler<RunTaskNowCommand, Guid>
{
    public async Task<Guid> HandleAsync(RunTaskNowCommand command, CancellationToken ct = default)
    {
        var task = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == command.Id, ct)
            ?? throw new DomainRuleException("任务不存在或已被删除。");
        var run = await execution.ExecuteAsync(task, TaskTrigger.Manual, ct)
            ?? throw new DomainRuleException("任务正在执行中，请稍后再试。");
        return run.Id;
    }
}

/// <summary>删除任务命令（连同执行历史）。</summary>
public sealed record DeleteTaskCommand(Guid Id) : ICommand<bool>;

public sealed class DeleteTaskHandler(ITaskDbContext db) : ICommandHandler<DeleteTaskCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteTaskCommand command, CancellationToken ct = default)
    {
        var affected = await db.Tasks.Where(t => t.Id == command.Id).ExecuteDeleteAsync(ct);
        if (affected > 0)
            await db.Runs.Where(r => r.TaskId == command.Id).ExecuteDeleteAsync(ct);
        return affected > 0;
    }
}

/// <summary>计算 Cron 下次触发时间（UTC）。调用方应先经聚合校验 Cron 合法性；此处兜底防裸异常。</summary>
internal static class CronExtensions
{
    public static DateTime NextOccurrence(string cron)
    {
        try
        {
            return CronExpression.Parse(cron.Trim(), CronFormat.Standard)
                    .GetNextOccurrence(DateTime.UtcNow, TimeZoneInfo.Utc)
                ?? DateTime.UtcNow.AddHours(1);
        }
        catch (CronFormatException ex)
        {
            throw new DomainRuleException($"Cron 表达式不合法：{ex.Message}");
        }
    }
}
