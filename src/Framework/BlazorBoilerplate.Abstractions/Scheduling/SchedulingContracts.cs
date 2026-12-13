namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台定时作业契约：任何模块实现并注册到 ITaskJobRegistry 即可获得调度、超时、重试与防重入能力。
/// 平台零持久化——作业执行结果只回传给调用方/进日志；要历史记录请写模块自己的库（参考 Platform.Tasks）。
/// </summary>
public interface ITaskJob
{
    /// <summary>作业键（全注册表唯一，不区分大小写）。</summary>
    string Name { get; }

    /// <summary>作业中文展示名称。</summary>
    string DisplayName { get; }

    /// <summary>作业功能说明。</summary>
    string Description { get; }

    /// <summary>默认参数 JSON 模板（无参数作业可为空字符串）。</summary>
    string DefaultPayload { get; }

    /// <summary>执行作业，返回成功标记与结果描述。</summary>
    Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default);
}

/// <summary>已注册作业元数据（供前端/管理界面动态渲染作业下拉、说明与默认参数）。</summary>
public sealed record TaskJobDescriptor(
    string Name,
    string DisplayName,
    string Description,
    string DefaultPayload);

/// <summary>带 Cron 调度的作业注册项（供调度引擎扫描触发）。</summary>
public sealed record ScheduledJobEntry(string JobName, string Cron);

/// <summary>一次作业执行的输入参数。</summary>
public sealed record TaskRunRequest(
    string? Payload = null,
    /// <summary>防重入：作业正在执行时直接跳过（返回 SkippedConcurrent 结果），默认开启。</summary>
    bool DisallowConcurrent = true,
    /// <summary>单次执行超时秒数（5–3600，默认 600）。</summary>
    int TimeoutSeconds = 600,
    /// <summary>失败后重试次数（0–5，指数退避 2s/4s/…，默认 0）。</summary>
    int MaxRetries = 0);

/// <summary>一次作业执行的最终结果。手动/定时语义（trigger）由调用方处理，平台只报告执行事实。</summary>
public sealed record TaskExecutionResult(
    bool Success,
    string Message,
    int Attempt,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    long DurationMs,
    /// <summary>true 表示因防重入跳过（未实际执行）。</summary>
    bool SkippedConcurrent = false);

/// <summary>
/// 作业注册表（并发安全）：模块运行期贡献作业、模块卸载按 moduleId 摘除。
/// 带注册到注册表，模块只依赖本契约（经宿主桥接单例注入）。
/// </summary>
public interface ITaskJobRegistry
{
    /// <summary>注册作业。jobName 重复或与已有注册冲突时抛 InvalidOperationException；cron 非空则纳入引擎调度（5 段分钟级 / 6 段秒级）。</summary>
    void Register(ITaskJob job, string? moduleId = null, string? cron = null);

    /// <summary>摘除指定模块注册的全部作业（模块卸载钩子调用）。</summary>
    void UnregisterModule(string moduleId);

    /// <summary>检查指定作业键是否已注册。</summary>
    bool Exists(string jobName);

    /// <summary>按作业键取作业实例。</summary>
    bool TryGet(string jobName, out ITaskJob? job);

    /// <summary>全部可用作业键。</summary>
    IReadOnlyList<string> JobNames { get; }

    /// <summary>全部可用作业元数据。</summary>
    IReadOnlyList<TaskJobDescriptor> Jobs { get; }

    /// <summary>全部带 Cron 的注册项（调度引擎每轮扫描的输入）。</summary>
    IReadOnlyList<ScheduledJobEntry> ScheduledJobs { get; }
}

/// <summary>
/// 作业执行器：超时、重试、防重入由平台统一提供，调用方只负责结果的持久化与语义（手动/定时）。
/// </summary>
public interface ITaskRunner
{
    /// <summary>
    /// 执行一次作业。作业未注册返回失败结果；防重入撞车返回 SkippedConcurrent=true（未实际执行）。
    /// 手动触发场景若需「执行中报 409」语义，由调用方检查 SkippedConcurrent 后自行抛业务异常。
    /// </summary>
    Task<TaskExecutionResult> RunAsync(string jobName, TaskRunRequest request, CancellationToken ct = default);
}
