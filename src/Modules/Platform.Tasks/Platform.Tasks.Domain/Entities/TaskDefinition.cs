using BlazorBoilerplate.Cqrs;

namespace Platform.Tasks.Domain;

/// <summary>定时任务模块权限点目录（模块自治声明，宿主 IPermissionCatalog 汇总生效）。</summary>
public static class TasksPermissions
{
    public static readonly (string Key, string Name)[] All =
    [
        ("Tasks.Read", "查看定时任务"),
        ("Tasks.Manage", "管理任务（创建 / 编辑 / 启停 / 删除）"),
        ("Tasks.Run", "手动触发任务"),
    ];
}

/// <summary>
/// 定时任务聚合：基于 Cron 表达式的周期任务定义（启停 + 上次/下次执行时间）。
/// Cron 表达式创建即校验（Cronos 解析）；任务定义不承载执行逻辑，
/// 执行由模块内 ITaskJob 注册表按 JobName 分发（见 Infrastructure/Jobs）。
/// </summary>
public sealed class TaskDefinition : ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public Guid Id { get; private set; }
    /// <summary>任务显示名。</summary>
    public string Name { get; private set; } = "";
    /// <summary>任务说明（可选）。</summary>
    public string Description { get; private set; } = "";
    /// <summary>内置作业键（模块 ITaskJob 注册表）。</summary>
    public string JobName { get; private set; } = "";
    /// <summary>5 段式 Cron 表达式。</summary>
    public string Cron { get; private set; } = "";
    /// <summary>作业执行参数（JSON 字符串，可选）。</summary>
    public string Payload { get; private set; } = "";
    /// <summary>单次执行超时保护（秒，范围 5 ~ 3600）。</summary>
    public int TimeoutSeconds { get; private set; } = 60;
    /// <summary>失败自动重试次数（范围 0 ~ 5）。</summary>
    public int MaxRetries { get; private set; }
    /// <summary>是否禁止并发重入（上一轮未结束时跳过本次触发）。</summary>
    public bool DisallowConcurrent { get; private set; } = true;
    /// <summary>是否启用（停用任务不被调度器触发）。</summary>
    public bool Enabled { get; private set; }
    /// <summary>上次执行时间（UTC，从未执行为 null）。</summary>
    public DateTime? LastRunAt { get; private set; }
    /// <summary>下次执行时间（UTC，停用为 null）。</summary>
    public DateTime? NextRunAt { get; private set; }
    /// <summary>创建时间（UTC，SQLite 排序兼容）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间（审计侦听器写入）。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人（审计侦听器写入）。</summary>
    public string? DeletedBy { get; private set; }


    private TaskDefinition() { }

    public static TaskDefinition Create(string name, string jobName, string cron,
        bool enabled = true, DateTime? nextRunAt = null, Guid? id = null,
        string? description = null, string? payload = null,
        int timeoutSeconds = 60, int maxRetries = 0, bool disallowConcurrent = true)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("任务名称不能为空。");
        if (string.IsNullOrWhiteSpace(jobName))
            throw new DomainRuleException("任务作业类型不能为空。");
        if (string.IsNullOrWhiteSpace(cron))
            throw new DomainRuleException("Cron 表达式不能为空。");

        ValidateCron(cron);

        return new TaskDefinition
        {
            Id = id ?? Guid.CreateVersion7(),
            Name = name.Trim(),
            Description = (description ?? "").Trim(),
            JobName = jobName.Trim(),
            Cron = cron.Trim(),
            Payload = (payload ?? "").Trim(),
            TimeoutSeconds = Math.Clamp(timeoutSeconds, 5, 3600),
            MaxRetries = Math.Clamp(maxRetries, 0, 5),
            DisallowConcurrent = disallowConcurrent,
            Enabled = enabled,
            LastRunAt = null,
            NextRunAt = enabled ? nextRunAt : null,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>更新定义（名称 / 描述 / Cron / 参数 / 执行策略）。作业类型创建后不可变（保证历史执行记录语义一致）。</summary>
    public void Update(string name, string cron,
        string? description = null, string? payload = null,
        int timeoutSeconds = 60, int maxRetries = 0, bool disallowConcurrent = true)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("任务名称不能为空。");
        if (string.IsNullOrWhiteSpace(cron))
            throw new DomainRuleException("Cron 表达式不能为空。");

        ValidateCron(cron);

        Name = name.Trim();
        Cron = cron.Trim();
        Description = (description ?? "").Trim();
        Payload = (payload ?? "").Trim();
        TimeoutSeconds = Math.Clamp(timeoutSeconds, 5, 3600);
        MaxRetries = Math.Clamp(maxRetries, 0, 5);
        DisallowConcurrent = disallowConcurrent;
    }

    private static void ValidateCron(string cron)
    {
        try
        {
            Cronos.CronExpression.Parse(cron.Trim(), Cronos.CronFormat.Standard);
        }
        catch (Cronos.CronFormatException ex)
        {
            throw new DomainRuleException($"Cron 表达式不合法：{ex.Message}");
        }
    }

    /// <summary>启用（计算下次执行时间）。</summary>
    public void Enable(DateTime nextRunAt)
    {
        Enabled = true;
        NextRunAt = nextRunAt;
    }

    /// <summary>停用（清空下次执行时间）。</summary>
    public void Disable()
    {
        Enabled = false;
        NextRunAt = null;
    }

    /// <summary>记录一次执行完成（更新上次执行时间与下次执行时间）。</summary>
    public void MarkRan(DateTime ranAtUtc, DateTime nextRunAt)
    {
        LastRunAt = ranAtUtc;
        NextRunAt = Enabled ? nextRunAt : null;
    }
}
