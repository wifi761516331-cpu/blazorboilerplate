using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

namespace Platform.Auditing.Application;

/// <summary>审计日志 OData 分页查询处理器。</summary>
public sealed class QueryAuditLogsHandler(IAuditDbContext db)
    : IQueryHandler<ODataQuery<AuditLogDto>, PagedResult<AuditLogDto>>
{
    public Task<PagedResult<AuditLogDto>> HandleAsync(ODataQuery<AuditLogDto> query, CancellationToken ct = default) =>
        db.AuditLogs.AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .ProjectToType<AuditLogDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

