using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// EF Core 标准服务端分页扩展：先执行 COUNT(*) 再按 OFFSET/LIMIT 拉取当前页，直接产出 <see cref="PagedResult{T}"/>；
/// 内置 Mapster 映射重载，彻底消除 Query Handler 中手写 <c>.Select(x =&gt; new XxxDto(...))</c> 样板。
/// </summary>
public static class QueryablePagingExtensions
{
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query,
        int pageIndex = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        var normalizedIndex = pageIndex < 1 ? 1 : pageIndex;
        var normalizedSize = pageSize <= 0 ? 10 : Math.Min(pageSize, 500);

        var total = await query.LongCountAsync(ct);
        var items = total == 0
            ? []
            : await query
                .Skip((normalizedIndex - 1) * normalizedSize)
                .Take(normalizedSize)
                .ToListAsync(ct);

        return new PagedResult<T>
        {
            Items = items,
            TotalCount = total,
            PageIndex = normalizedIndex,
            PageSize = normalizedSize
        };
    }

    public static Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query,
        PagedRequest request,
        CancellationToken ct = default) =>
        query.ToPagedResultAsync(request.NormalizedPageIndex, request.NormalizedPageSize, ct);

    /// <summary>
    /// 服务端分页 + Mapster 自动映射为 DTO：SQL 层仅拉取当前页实体，再用 Mapster 编译委托高速映射，
    /// 兼容任意 positional record 与 class DTO，无 EF Core 翻译限制。
    /// </summary>
    public static async Task<PagedResult<TDto>> ToPagedResultAsync<TSource, TDto>(
        this IQueryable<TSource> query,
        int pageIndex = 1,
        int pageSize = 10,
        TypeAdapterConfig? config = null,
        CancellationToken ct = default)
    {
        var normalizedIndex = pageIndex < 1 ? 1 : pageIndex;
        var normalizedSize = pageSize <= 0 ? 10 : Math.Min(pageSize, 500);

        var total = await query.LongCountAsync(ct);
        if (total == 0)
            return PagedResult<TDto>.Empty(normalizedIndex, normalizedSize);

        var entities = await query
            .Skip((normalizedIndex - 1) * normalizedSize)
            .Take(normalizedSize)
            .ToListAsync(ct);

        var dtos = config is null
            ? entities.Adapt<List<TDto>>()
            : entities.Adapt<List<TDto>>(config);

        return new PagedResult<TDto>
        {
            Items = dtos,
            TotalCount = total,
            PageIndex = normalizedIndex,
            PageSize = normalizedSize
        };
    }

    public static Task<PagedResult<TDto>> ToPagedResultAsync<TSource, TDto>(
        this IQueryable<TSource> query,
        PagedRequest request,
        TypeAdapterConfig? config = null,
        CancellationToken ct = default) =>
        query.ToPagedResultAsync<TSource, TDto>(request.NormalizedPageIndex, request.NormalizedPageSize, config, ct);
}
