namespace BlazorBoilerplate.Scheduling;

/// <summary>平台调度配置（IConfiguration 节 BlazorBoilerplate:Scheduling，支持热读）。</summary>
public sealed class SchedulingOptions
{
    public const string SectionName = "BlazorBoilerplate:Scheduling";

    /// <summary>是否启用本节点的定时调度引擎（默认 true；集群模式下已内置分布式锁与 Cron 槽位去重，支持多 Worker 副本高可用）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>引擎扫描间隔秒数（下限 1，默认 30）。</summary>
    public int ScanIntervalSeconds { get; set; } = 30;

    /// <summary>引擎触发作业的默认超时秒数（默认 600）。</summary>
    public int TimeoutSeconds { get; set; } = 600;

    /// <summary>引擎触发作业的默认重试次数（默认 0）。</summary>
    public int MaxRetries { get; set; } = 0;

    /// <summary>单轮到期作业最大并发执行数（默认 4，避免单个慢作业阻塞其余到期作业）。</summary>
    public int MaxConcurrentJobs { get; set; } = 4;
}
