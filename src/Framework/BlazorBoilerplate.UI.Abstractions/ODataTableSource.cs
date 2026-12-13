using System.Globalization;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 服务端 OData 字段白名单：UI 列名必须经白名单校验并归一化，防止任意字段拼接。
/// </summary>
public sealed class ODataFieldMap
{
    private readonly HashSet<string> _allowed;

    public ODataFieldMap(IEnumerable<string> allowedFields) =>
        _allowed = new HashSet<string>(allowedFields, StringComparer.OrdinalIgnoreCase);

    public bool IsAllowed(string field) => _allowed.Contains(field);

    public string Resolve(string field) =>
        _allowed.TryGetValue(field, out var canonical)
            ? canonical
            : throw new InvalidOperationException($"OData field '{field}' is not in the allow list.");
}

/// <summary>OData 排序描述符。</summary>
public sealed record ODataSort(string Field, bool Descending);

/// <summary>表头列筛选描述符（兼容 AntDesign TableFilterCompareOperator / TableFilterCondition）。</summary>
public sealed record ODataColumnFilter(string Field, string Operator, object? Value, bool UseOr = false);

/// <summary>表格服务端 OData 查询请求（分页 + 排序 + 表头列筛选 + 额外筛选条件）。</summary>
public sealed record ODataTableRequest(
    int PageIndex = 1,
    int PageSize = 10,
    IReadOnlyList<ODataSort>? Sorts = null,
    IReadOnlyList<string>? Filters = null,
    IReadOnlyList<ODataColumnFilter>? ColumnFilters = null);

/// <summary>
/// 跨模块复用的服务端 OData 表格数据源：
/// 统一将页码、页大小、列排序（$orderby，经字段白名单校验）、表头下拉列筛选与额外筛选条件（$filter）组装为 OData URL，
/// 并通过 <c>GetPagedAsync</c> 拉取标准 <see cref="PagedResult{TItem}"/>。
/// </summary>
public sealed class ODataTableSource<TItem>(string endpoint, ODataFieldMap fieldMap)
{
    public string BuildUrl(ODataTableRequest request)
    {
        string? orderBy = null;
        if (request.Sorts is { Count: > 0 })
        {
            var parts = request.Sorts
                .Where(s => !string.IsNullOrWhiteSpace(s.Field) && fieldMap.IsAllowed(s.Field))
                .Select(s => fieldMap.Resolve(s.Field) + (s.Descending ? " desc" : ""))
                .ToList();
            if (parts.Count > 0)
                orderBy = string.Join(",", parts);
        }

        var filterParts = new List<string>();
        if (request.Filters is { Count: > 0 })
            filterParts.AddRange(request.Filters.Where(f => !string.IsNullOrWhiteSpace(f)));

        if (request.ColumnFilters is { Count: > 0 })
        {
            foreach (var group in request.ColumnFilters
                .Where(f => !string.IsNullOrWhiteSpace(f.Field) && fieldMap.IsAllowed(f.Field))
                .GroupBy(f => fieldMap.Resolve(f.Field), StringComparer.OrdinalIgnoreCase))
            {
                var exprs = group
                    .Select(f => FormatColumnFilter(group.Key, f.Operator, f.Value))
                    .Where(e => !string.IsNullOrWhiteSpace(e))
                    .Cast<string>()
                    .ToList();

                if (exprs.Count == 1)
                    filterParts.Add(exprs[0]);
                else if (exprs.Count > 1)
                {
                    var joiner = group.Any(f => f.UseOr) ? " or " : " and ";
                    filterParts.Add($"({string.Join(joiner, exprs)})");
                }
            }
        }

        var filter = filterParts.Count > 0 ? string.Join(" and ", filterParts) : null;
        return ODataQueryUrl.Build(endpoint, request.PageIndex, request.PageSize, filter, orderBy);
    }

    public Task<PagedResult<TItem>> LoadAsync(HttpClient client, ODataTableRequest request, CancellationToken ct = default) =>
        client.GetPagedAsync<TItem>(BuildUrl(request), ct);

    private static string? FormatColumnFilter(string field, string op, object? value)
    {
        var normalized = (op ?? "Equals").Trim();
        if (normalized.Equals("IsNull", StringComparison.OrdinalIgnoreCase))
            return $"{field} eq null";
        if (normalized.Equals("IsNotNull", StringComparison.OrdinalIgnoreCase))
            return $"{field} ne null";

        if (value is null)
            return null;

        if (value is string s && string.IsNullOrWhiteSpace(s))
            return null;

        if (normalized.Equals("TheSameDateWith", StringComparison.OrdinalIgnoreCase) && TryParseDate(value, out var date))
        {
            var start = date.Date.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            var end = date.Date.AddDays(1).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return $"({field} ge {start} and {field} lt {end})";
        }

        var literal = FormatLiteral(value);
        return normalized.ToLowerInvariant() switch
        {
            "contains" => $"contains({field},{ODataQueryUrl.Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")})",
            "notcontains" => $"not contains({field},{ODataQueryUrl.Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")})",
            "startswith" => $"startswith({field},{ODataQueryUrl.Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")})",
            "endswith" => $"endswith({field},{ODataQueryUrl.Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")})",
            "equals" or "eq" => $"{field} eq {literal}",
            "notequals" or "ne" => $"{field} ne {literal}",
            "greaterthan" or "gt" => $"{field} gt {literal}",
            "greaterthanorequals" or "ge" => $"{field} ge {literal}",
            "lessthan" or "lt" => $"{field} lt {literal}",
            "lessthanorequals" or "le" => $"{field} le {literal}",
            _ => $"{field} eq {literal}"
        };
    }

    private static string FormatLiteral(object value) => value switch
    {
        bool b => b ? "true" : "false",
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
            => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        Guid g => g.ToString("D"),
        DateTime dt => dt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        _ => ODataQueryUrl.Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")
    };

    private static bool TryParseDate(object value, out DateTime dt)
    {
        if (value is DateTime d) { dt = d; return true; }
        if (value is DateTimeOffset dto) { dt = dto.DateTime; return true; }
        return DateTime.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt);
    }
}
