using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Validator;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;

namespace BlazorBoilerplate.Persistence;

/// <summary>
/// 通用 OData 分页查询消息：控制器只需将 <see cref="ODataQueryOptions{TDto}"/> 封装为本消息派发给 <see cref="IDispatcher"/>，
/// 保持控制器为纯薄 HTTP 适配器（零 EF Core / DbContext 依赖），同时无需为每个列表重复定义 Query Record。
/// </summary>
public sealed record ODataQuery<TDto>(ODataQueryOptions<TDto> Options) : IQuery<PagedResult<TDto>>;

/// <summary>
/// OData 查询扩展：结合 <c>AddOData(o =&gt; o.EnableQueryFeatures())</c> 与 <see cref="ODataQueryOptions{T}"/>，
/// 将 <c>$filter</c> / <c>$orderby</c> / <c>$skip</c> / <c>$top</c> 下推到 EF Core SQL，
/// 并直接产出统一分页信封 <see cref="PagedResult{T}"/>（无需全局 EDM，不破坏模块热加载）。
/// </summary>
public static class ODataQueryableExtensions
{
    private static readonly ODataQuerySettings EfCoreQuerySettings = new()
    {
        HandleNullPropagation = HandleNullPropagationOption.False,
        EnsureStableOrdering = false
    };

    /// <summary>
    /// 在 EF Core <see cref="IQueryable{T}"/> 上应用 OData <c>$filter</c> / <c>$orderby</c> / <c>$skip</c> / <c>$top</c>，
    /// 自动在 <c>$filter</c> 之后计算 <c>TotalCount</c> 并返回 <see cref="PagedResult{T}"/>。
    /// </summary>
    public static async Task<PagedResult<T>> ToODataPagedResultAsync<T>(
        this IQueryable<T> query,
        ODataQueryOptions<T>? odata,
        int defaultPageSize = 10,
        int maxTop = 500,
        CancellationToken ct = default)
    {
        if (odata is null)
            return await query.ToPagedResultAsync(1, defaultPageSize, ct);

        odata.Validate(new ODataValidationSettings
        {
            MaxTop = maxTop,
            MaxNodeCount = 100,
            MaxOrderByNodeCount = 5,
            MaxAnyAllExpressionDepth = 2,
            AllowedQueryOptions =
                AllowedQueryOptions.Filter |
                AllowedQueryOptions.OrderBy |
                AllowedQueryOptions.Top |
                AllowedQueryOptions.Skip |
                AllowedQueryOptions.Count
        });

        var filtered = odata.Filter is not null
            ? (IQueryable<T>)odata.Filter.ApplyTo(query, EfCoreQuerySettings)
            : query;

        var top = odata.Top?.Value ?? defaultPageSize;
        var pageSize = top <= 0 ? defaultPageSize : Math.Min(top, maxTop);
        var skip = Math.Max(0, odata.Skip?.Value ?? 0);
        var pageIndex = (skip / pageSize) + 1;

        var total = await filtered.LongCountAsync(ct);
        if (total == 0)
            return PagedResult<T>.Empty(pageIndex, pageSize);

        var ordered = odata.OrderBy is not null
            ? (IQueryable<T>)odata.OrderBy.ApplyTo(filtered, EfCoreQuerySettings)
            : filtered;

        var items = await ordered
            .Skip(skip)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<T>
        {
            Items = items,
            TotalCount = total,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }
}
