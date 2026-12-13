using System.Collections.Concurrent;
using Cronos;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling;

/// <summary>平台内置作业归属的虚拟模块 Id（卸载摘除对其免疫）。</summary>
public static class SchedulingConstants
{
    public const string PlatformModuleId = "__platform__";
}

/// <summary>
/// 作业注册表（并发安全）：作业键 →（作业实例、归属模块、可选 Cron）。
/// 重名注册抛 InvalidOperationException；模块卸载按 moduleId 摘除，__platform__ 免疫。
/// </summary>
public sealed class TaskJobRegistry(ILogger<TaskJobRegistry> logger) : ITaskJobRegistry
{
    private sealed record Entry(ITaskJob Job, string ModuleId, string? Cron);

    private readonly ConcurrentDictionary<string, Entry> _jobs = new(StringComparer.OrdinalIgnoreCase);

    public void Register(ITaskJob job, string? moduleId = null, string? cron = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (string.IsNullOrWhiteSpace(job.Name))
            throw new InvalidOperationException("作业键（Name）不能为空。");
        if (!string.IsNullOrWhiteSpace(cron))
            EnsureValidCron(cron!, job.Name);

        var entry = new Entry(job, string.IsNullOrWhiteSpace(moduleId) ? SchedulingConstants.PlatformModuleId : moduleId!, cron);
        if (!_jobs.TryAdd(job.Name, entry))
            throw new InvalidOperationException($"作业键「{job.Name}」已被注册（模块 {_jobs[job.Name].ModuleId}），不可重复注册。");

        logger.LogInformation("作业「{JobName}」已注册（模块 {ModuleId}{Cron}）",
            job.Name, entry.ModuleId, entry.Cron is null ? "" : $"，Cron {entry.Cron}");
    }

    public void UnregisterModule(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || moduleId == SchedulingConstants.PlatformModuleId)
            return;

        var removed = 0;
        foreach (var (name, entry) in _jobs)
        {
            if (entry.ModuleId != moduleId)
                continue;
            if (_jobs.TryRemove(new KeyValuePair<string, Entry>(name, entry)))
                removed++;
        }
        if (removed > 0)
            logger.LogInformation("模块 {ModuleId} 摘除 {Count} 个作业", moduleId, removed);
    }

    public bool Exists(string jobName) => _jobs.ContainsKey(jobName);

    public bool TryGet(string jobName, out ITaskJob? job)
    {
        if (_jobs.TryGetValue(jobName, out var entry))
        {
            job = entry.Job;
            return true;
        }
        job = null;
        return false;
    }

    public IReadOnlyList<string> JobNames => [.. _jobs.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)];

    public IReadOnlyList<TaskJobDescriptor> Jobs => [.. _jobs.Values
        .OrderBy(e => e.Job.Name, StringComparer.OrdinalIgnoreCase)
        .Select(e => new TaskJobDescriptor(e.Job.Name, e.Job.DisplayName, e.Job.Description, e.Job.DefaultPayload))];

    public IReadOnlyList<ScheduledJobEntry> ScheduledJobs => [.. _jobs.Values
        .Where(e => e.Cron is not null)
        .Select(e => new ScheduledJobEntry(e.Job.Name, e.Cron!))];

    private static void EnsureValidCron(string cron, string jobName)
    {
        try
        {
            CronExpression.Parse(cron.Trim(), DetectFormat(cron));
        }
        catch (CronFormatException ex)
        {
            throw new InvalidOperationException($"作业「{jobName}」的 Cron 表达式不合法：{ex.Message}");
        }
    }

    /// <summary>6 段式按秒级解析，5 段式按分钟级解析（与 Tasks 模块任务定义兼容）。</summary>
    public static CronFormat DetectFormat(string cron)
        => cron.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 6
            ? CronFormat.IncludeSeconds
            : CronFormat.Standard;
}
