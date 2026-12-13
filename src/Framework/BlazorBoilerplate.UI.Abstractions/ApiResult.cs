namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台统一 API 响应包装（无载荷）：替代零散的 NoContent / { ok = true } / { error = ... }。
/// </summary>
public class ApiResult
{
    public bool Success { get; init; }
    public int Code { get; init; } = 200;
    public string Message { get; init; } = "";
    public string? TraceId { get; init; }

    public static ApiResult Ok(string message = "") =>
        new() { Success = true, Code = 200, Message = message };

    public static ApiResult Fail(string message, int code = 400, string? traceId = null) =>
        new() { Success = false, Code = code, Message = message, TraceId = traceId };
}

/// <summary>
/// 平台统一 API 响应包装（带强类型数据载荷）。
/// </summary>
public class ApiResult<T> : ApiResult
{
    public T? Data { get; init; }

    public static ApiResult<T> Ok(T? data, string message = "") =>
        new() { Success = true, Code = 200, Data = data, Message = message };

    public new static ApiResult<T> Fail(string message, int code = 400, string? traceId = null) =>
        new() { Success = false, Code = code, Message = message, TraceId = traceId };
}

/// <summary>
/// 标准分页查询请求参数（支持关键词与排序字段）。
/// </summary>
public sealed record PagedRequest(
    int PageIndex = 1,
    int PageSize = 10,
    string? Keyword = null,
    string? OrderBy = null)
{
    public int NormalizedPageIndex => PageIndex < 1 ? 1 : PageIndex;
    public int NormalizedPageSize => PageSize <= 0 ? 10 : Math.Min(PageSize, 500);
}

/// <summary>
/// 标准服务端分页结果：包含当前页数据、总条数、页码、页大小与总页数。
/// </summary>
public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public long TotalCount { get; init; }
    public int PageIndex { get; init; } = 1;
    public int PageSize { get; init; } = 10;
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPreviousPage => PageIndex > 1;
    public bool HasNextPage => PageIndex < TotalPages;

    public static PagedResult<T> Empty(int pageIndex = 1, int pageSize = 10) =>
        new() { Items = [], TotalCount = 0, PageIndex = Math.Max(1, pageIndex), PageSize = pageSize <= 0 ? 10 : pageSize };
}

