using System.Diagnostics;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Scheduling.Jobs;

/// <summary>系统资源巡检作业（平台内置）：采集内存占用、线程数、GC 回收次数与运行时长。</summary>
public sealed class SystemHealthJob : ITaskJob
{
    public string Name => "system-health";
    public string DisplayName => "系统资源巡检";
    public string Description => "采集当前服务进程内存占用、托管堆、线程池状态、GC 回收次数与运行时长。";
    public string DefaultPayload => "";

    public Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default)
    {
        using var proc = Process.GetCurrentProcess();
        var workingSetMb = proc.WorkingSet64 / 1024d / 1024d;
        var managedMb = GC.GetTotalMemory(false) / 1024d / 1024d;
        var uptime = DateTime.UtcNow - proc.StartTime.ToUniversalTime();
        var uptimeText = uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}天{uptime.Hours}小时"
            : $"{uptime.Hours}小时{uptime.Minutes}分钟";

        var message = $"内存 {workingSetMb:F1} MB（托管 {managedMb:F1} MB），线程 {ThreadPool.ThreadCount}，"
            + $"GC({GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)})，已运行 {uptimeText}";
        return Task.FromResult((true, message));
    }
}
