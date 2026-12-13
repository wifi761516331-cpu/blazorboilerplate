using BlazorBoilerplate.Cqrs;
namespace Platform.Tasks.Domain;

/// <summary>任务触发方式。</summary>
public enum TaskTrigger
{
    /// <summary>调度器按 Cron 自动触发。</summary>
    Scheduled = 0,
    /// <summary>用户手动立即执行。</summary>
    Manual = 1,
}

/// <summary>
/// 任务执行历史（append-only 事件流）：每次调度/手动触发都记录一条。
/// 执行历史不可修改，只允许随任务删除一并清理。
/// </summary>
public sealed class TaskRun : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    public Guid Id { get; private set; }
    /// <summary>所属任务 Id。</summary>
    public Guid TaskId { get; private set; }
    /// <summary>任务名快照（任务删除后历史仍可读）。</summary>
    public string TaskName { get; private set; } = "";
    /// <summary>触发方式。</summary>
    public TaskTrigger Trigger { get; private set; }
    /// <summary>是否成功。</summary>
    public bool Success { get; private set; }
    /// <summary>执行结果描述 / 异常消息。</summary>
    public string Message { get; private set; } = "";
    /// <summary>尝试次数（1 起步，重试后递增）。</summary>
    public int Attempt { get; private set; } = 1;
    /// <summary>耗时（毫秒）。</summary>
    public long DurationMs { get; private set; }
    /// <summary>开始时间（UTC）。</summary>
    public DateTime StartedAt { get; private set; }
    /// <summary>结束时间（UTC）。</summary>
    public DateTime FinishedAt { get; private set; }

    private TaskRun() { }

    public static TaskRun Start(Guid taskId, string taskName, TaskTrigger trigger, DateTime startedAtUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TaskId = taskId,
            TaskName = taskName,
            Trigger = trigger,
            Attempt = 1,
            StartedAt = startedAtUtc,
        };

    public TaskRun Complete(bool success, string message, DateTime finishedAtUtc, int attempt = 1)
    {
        Success = success;
        Message = message ?? "";
        Attempt = Math.Max(1, attempt);
        FinishedAt = finishedAtUtc;
        DurationMs = (long)(FinishedAt - StartedAt).TotalMilliseconds;
        return this;
    }
}
