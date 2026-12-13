namespace Platform.Tasks.Application;

/// <summary>任务 OData 查询投影 DTO。</summary>
public sealed class TaskDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>内置作业键。</summary>
    public string JobName { get; set; } = "";
    /// <summary>5 段式 Cron 表达式。</summary>
    public string Cron { get; set; } = "";
    public string Payload { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 60;
    public int MaxRetries { get; set; }
    public bool DisallowConcurrent { get; set; } = true;
    public bool Enabled { get; set; }
    public DateTime? LastRunAt { get; set; }
    public DateTime? NextRunAt { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>执行历史 OData 查询投影 DTO。</summary>
public sealed class TaskRunDto
{
    public Guid Id { get; set; }
    public Guid TaskId { get; set; }
    public string TaskName { get; set; } = "";
    /// <summary>触发方式（int：0 Scheduled / 1 Manual）。</summary>
    public int Trigger { get; set; }
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public int Attempt { get; set; } = 1;
    public long DurationMs { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }
}

/// <summary>Cron 表达式实时校验与未来触发时间预览结果。</summary>
public sealed record CronPreviewResult(
    bool Valid,
    string? Error,
    DateTime[] NextOccurrencesUtc);

/// <summary>定时任务模块运行时热配置（供前端新建任务弹窗动态预填默认值）。</summary>
public sealed record TaskConfigDto(
    int ScanIntervalSeconds,
    int DefaultTimeoutSeconds,
    int RunHistoryRetentionDays);
