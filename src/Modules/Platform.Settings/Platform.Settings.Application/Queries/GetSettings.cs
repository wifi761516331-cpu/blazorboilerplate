using System.ComponentModel.DataAnnotations;
using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Settings.Application;

/// <summary>设置项视图（OData 查询投影 DTO）。</summary>
public sealed class SettingDto
{
    [Key]
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>设置列表 OData 分页查询处理器（自动排除 UserPref:*）。</summary>
public sealed class QuerySettingsHandler(IPlatformDbContext db)
    : IQueryHandler<ODataQuery<SettingDto>, PagedResult<SettingDto>>
{
    public Task<PagedResult<SettingDto>> HandleAsync(ODataQuery<SettingDto> query, CancellationToken ct = default) =>
        db.Settings.AsNoTracking()
            .Where(r => !r.Key.StartsWith("UserPref:"))
            .OrderBy(r => r.Key)
            .ProjectToType<SettingDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>查询：设置列表（可按键模糊过滤）。</summary>
public sealed record GetSettingsQuery(string? Search = null) : IQuery<SettingDto[]>;

/// <summary>设置列表查询处理器。</summary>
public sealed class GetSettingsHandler(IPlatformDbContext db)
    : IQueryHandler<GetSettingsQuery, SettingDto[]>
{
    public async Task<SettingDto[]> HandleAsync(GetSettingsQuery query, CancellationToken ct = default)
    {
        var entries = await db.Settings.AsNoTracking()
            .Where(r => !r.Key.StartsWith("UserPref:"))
            .OrderBy(r => r.Key)
            .Select(r => new SettingDto { Key = r.Key, Value = r.Value })
            .ToListAsync(ct);

        return entries
            .Where(e => string.IsNullOrWhiteSpace(query.Search) ||
                        e.Key.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
