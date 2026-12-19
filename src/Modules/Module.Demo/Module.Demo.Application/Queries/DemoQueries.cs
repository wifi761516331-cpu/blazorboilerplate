using System.Text;
using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Module.Demo.Application;

public sealed record DemoCsvExportDto(byte[] Content, string ContentType, string FileName);

// ── Queries ──
public sealed record GetDemoStatsQuery : IQuery<DemoStatsDto>;
public sealed record ExportDemoCsvQuery : IQuery<DemoCsvExportDto>;

public sealed class ListDemoItemsHandler(IDemoDbContext db)
    : IQueryHandler<ODataQuery<DemoItemDto>, PagedResult<DemoItemDto>>
{
    public Task<PagedResult<DemoItemDto>> HandleAsync(ODataQuery<DemoItemDto> query, CancellationToken ct = default) =>
        db.Items.AsNoTracking()
            .OrderBy(x => x.Priority)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ProjectToType<DemoItemDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

public sealed class GetDemoStatsHandler(IDemoDbContext db, DemoEventTracker tracker, ISettingsService settings) : IQueryHandler<GetDemoStatsQuery, DemoStatsDto>
{
    public async Task<DemoStatsDto> HandleAsync(GetDemoStatsQuery query, CancellationToken ct = default)
    {
        var all = await db.Items.AsNoTracking().ToListAsync(ct);
        var cats = all.Select(x => x.Category).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        var enabled = all.Count(x => x.IsEnabled);
        var csvExportEnabled = await settings.GetBoolAsync("demo.enableCsvExport", true, ct);
        return new DemoStatsDto(all.Count, enabled, all.Count - enabled, cats.Length, cats, tracker.Count, tracker.LastSummary, csvExportEnabled);
    }
}

public sealed class ExportDemoCsvHandler(IDemoDbContext db, ISettingsService settings) : IQueryHandler<ExportDemoCsvQuery, DemoCsvExportDto>
{
    public async Task<DemoCsvExportDto> HandleAsync(ExportDemoCsvQuery query, CancellationToken ct = default)
    {
        if (!await settings.GetBoolAsync("demo.enableCsvExport", true, ct))
            throw new DomainRuleException("管理员已在模块配置中禁用 CSV 导出功能。");

        var items = await db.Items.AsNoTracking()
            .OrderBy(x => x.Priority)
            .ThenByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);
        var sb = new StringBuilder();
        sb.AppendLine("Code,Title,Category,Priority,IsEnabled,CreatedBy,CreatedAtUtc");
        foreach (var x in items)
        {
            sb.AppendLine($"{Csv(x.Code)},{Csv(x.Title)},{Csv(x.Category)},{x.Priority},{x.IsEnabled},{Csv(x.CreatedBy)},{x.CreatedAtUtc:O}");
        }
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new DemoCsvExportDto(bytes, "text/csv; charset=utf-8", $"demo-items-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
    }

    private static string Csv(string? value)
    {
        var v = value ?? "";
        return v.Contains(',') || v.Contains('"') || v.Contains('\n')
            ? $"\"{v.Replace("\"", "\"\"")}\""
            : v;
    }
}
