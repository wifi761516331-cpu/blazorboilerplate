namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 前端构造 OData 分页查询 URL 的轻量辅助工具（统一 <c>$top</c>/<c>$skip</c>/<c>$filter</c>/<c>$orderby</c> 与单引号转义）。
/// </summary>
public static class ODataQueryUrl
{
    public static string Build(
        string baseUrl,
        int pageIndex = 1,
        int pageSize = 10,
        string? filter = null,
        string? orderBy = null)
    {
        var idx = pageIndex < 1 ? 1 : pageIndex;
        var size = pageSize <= 0 ? 10 : pageSize;
        var skip = (idx - 1) * size;
        var sep = baseUrl.Contains('?') ? "&" : "?";
        var url = $"{baseUrl}{sep}$top={size}&$skip={skip}";
        if (!string.IsNullOrWhiteSpace(filter))
            url += $"&$filter={Uri.EscapeDataString(filter)}";
        if (!string.IsNullOrWhiteSpace(orderBy))
            url += $"&$orderby={Uri.EscapeDataString(orderBy)}";
        return url;
    }

    /// <summary>将字符串转义为 OData 字符串字面量（<c>'...'</c>，内部单引号双写）。</summary>
    public static string Quote(string value) =>
        $"'{value.Trim().Replace("'", "''")}'";

    /// <summary>构造多字段 OR 模糊匹配表达式：<c>contains(F1,'k') or contains(F2,'k')</c>。</summary>
    public static string ContainsAny(string keyword, params string[] fields)
    {
        var lit = Quote(keyword);
        var expr = string.Join(" or ", fields.Select(f => $"contains({f},{lit})"));
        return fields.Length > 1 ? $"({expr})" : expr;
    }
}

