namespace Platform.Auditing.Application;

/// <summary>OData 查询投影 DTO（与聚合解耦，控制器 [EnableQuery] 直接消费）。</summary>
public sealed class AuditLogDto
{
    public Guid Id { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string Actor { get; set; } = "";
    public string? Ip { get; set; }
    public string Detail { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>HTTP 方法（POST/PUT/DELETE/PATCH；旧数据为 null）。</summary>
    public string? Method { get; set; }
    /// <summary>响应状态码。</summary>
    public int? StatusCode { get; set; }
    /// <summary>服务端耗时（毫秒）。</summary>
    public long? ElapsedMs { get; set; }
    /// <summary>请求 User-Agent。</summary>
    public string? UserAgent { get; set; }
    /// <summary>查询字符串（不含 ?）。</summary>
    public string? QueryString { get; set; }
    /// <summary>请求体（JSON，敏感键已脱敏，超长截断）。</summary>
    public string? RequestBody { get; set; }
}
