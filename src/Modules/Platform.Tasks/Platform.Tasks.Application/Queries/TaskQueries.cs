using Cronos;
using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Tasks.Application;

/// <summary>定时任务 OData 分页查询处理器。</summary>
public sealed class QueryTasksHandler(ITaskDbContext db)
    : IQueryHandler<ODataQuery<TaskDto>, PagedResult<TaskDto>>
{
    public Task<PagedResult<TaskDto>> HandleAsync(ODataQuery<TaskDto> query, CancellationToken ct = default) =>
        db.Tasks.AsNoTracking()
            .OrderByDescending(t => t.CreatedAtUtc)
            .ProjectToType<TaskDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>任务执行历史 OData 分页查询处理器。</summary>
public sealed class QueryTaskRunsHandler(ITaskDbContext db)
    : IQueryHandler<ODataQuery<TaskRunDto>, PagedResult<TaskRunDto>>
{
    public Task<PagedResult<TaskRunDto>> HandleAsync(ODataQuery<TaskRunDto> query, CancellationToken ct = default) =>
        db.Runs.AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .ProjectToType<TaskRunDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>查询已注册的内置作业键列表。</summary>
public sealed record ListTaskJobNamesQuery : IQuery<IReadOnlyList<string>>;

public sealed class ListTaskJobNamesHandler(ITaskJobRegistry jobs)
    : IQueryHandler<ListTaskJobNamesQuery, IReadOnlyList<string>>
{
    public Task<IReadOnlyList<string>> HandleAsync(ListTaskJobNamesQuery query, CancellationToken ct = default)
        => Task.FromResult(jobs.JobNames);
}

/// <summary>查询已注册的内置作业元数据（名称、中文名、说明、默认参数）。</summary>
public sealed record ListTaskJobsQuery : IQuery<IReadOnlyList<TaskJobDescriptor>>;

public sealed class ListTaskJobsHandler(ITaskJobRegistry jobs)
    : IQueryHandler<ListTaskJobsQuery, IReadOnlyList<TaskJobDescriptor>>
{
    public Task<IReadOnlyList<TaskJobDescriptor>> HandleAsync(ListTaskJobsQuery query, CancellationToken ct = default)
        => Task.FromResult(jobs.Jobs);
}

/// <summary>实时校验 5 段式 Cron 表达式并计算未来 N 次触发时间（UTC）。</summary>
public sealed record PreviewCronQuery(string Cron, int Count = 5) : IQuery<CronPreviewResult>;

public sealed class PreviewCronHandler : IQueryHandler<PreviewCronQuery, CronPreviewResult>
{
    public Task<CronPreviewResult> HandleAsync(PreviewCronQuery query, CancellationToken ct = default)
    {
        var cron = (query.Cron ?? "").Trim();
        if (string.IsNullOrEmpty(cron))
            return Task.FromResult(new CronPreviewResult(false, "Cron 表达式不能为空。", []));

        try
        {
            var expr = CronExpression.Parse(cron, CronFormat.Standard);
            var count = Math.Clamp(query.Count, 1, 10);
            var list = new List<DateTime>(count);
            var cursor = DateTime.UtcNow;
            for (var i = 0; i < count; i++)
            {
                var next = expr.GetNextOccurrence(cursor, TimeZoneInfo.Utc);
                if (next is null) break;
                list.Add(next.Value);
                cursor = next.Value;
            }
            return Task.FromResult(new CronPreviewResult(true, null, [.. list]));
        }
        catch (CronFormatException ex)
        {
            return Task.FromResult(new CronPreviewResult(false, $"Cron 格式无效：{ex.Message}", []));
        }
    }
}

/// <summary>查询定时任务模块当前热配置。</summary>
public sealed record GetTaskConfigQuery : IQuery<TaskConfigDto>;

public sealed class GetTaskConfigHandler(ISettingsService settings)
    : IQueryHandler<GetTaskConfigQuery, TaskConfigDto>
{
    public Task<TaskConfigDto> HandleAsync(GetTaskConfigQuery query, CancellationToken ct = default) =>
        Task.FromResult(new TaskConfigDto(
            settings.GetInt("tasks.scanIntervalSeconds", 30, 5, 300),
            settings.GetInt("tasks.defaultTimeoutSeconds", 60, 5, 3600),
            settings.GetInt("tasks.runHistoryRetentionDays", 30, 1, 3650)));
}
