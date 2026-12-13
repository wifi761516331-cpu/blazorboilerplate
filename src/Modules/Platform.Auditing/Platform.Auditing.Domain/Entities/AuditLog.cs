using BlazorBoilerplate.Cqrs;

namespace Platform.Auditing.Domain;

/// <summary>审计模块权限点目录（模块自治声明，宿主 IPermissionCatalog 汇总生效）。</summary>
public static class AuditingPermissions
{
    public static readonly (string Key, string Name)[] All =
    [
        ("Auditing.Logs.Read", "查看审计日志"),
        ("Auditing.Logs.Create", "记录审计事件"),
        ("Auditing.Logs.Delete", "清理审计日志"),
    ];
}

/// <summary>
/// 审计日志聚合：系统操作事件的 append-only 记录（不可修改、只允许按保留期清理）。
/// 审计是事件流而非业务状态，因此聚合只负责创建时校验，不提供修改语义。
/// </summary>
public sealed class AuditLog : IAuditableEntity
{
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    public Guid Id { get; private set; }
    /// <summary>操作类型：Login / Logout / Create / Update / Delete / Export / Import …</summary>
    public string Action { get; private set; } = "";
    /// <summary>作用对象类型：User / Role / Setting / File …（可为 "System"）</summary>
    public string Entity { get; private set; } = "";
    /// <summary>作用对象标识（字符串形式，便于跨类型统一）。</summary>
    public string? EntityId { get; private set; }
    /// <summary>操作者（邮箱或系统标识）。</summary>
    public string Actor { get; private set; } = "";
    /// <summary>操作来源 IP。</summary>
    public string? Ip { get; private set; }
    /// <summary>事件描述。</summary>
    public string Detail { get; private set; } = "";
    /// <summary>发生时间（UTC，SQLite 排序兼容）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    // ── 结构化详情（HTTP 审计专用，旧数据为 null）───────────────
    /// <summary>HTTP 方法（POST/PUT/DELETE/PATCH）。</summary>
    public string? Method { get; private set; }
    /// <summary>响应状态码。</summary>
    public int? StatusCode { get; private set; }
    /// <summary>服务端耗时（毫秒）。</summary>
    public long? ElapsedMs { get; private set; }
    /// <summary>请求 User-Agent。</summary>
    public string? UserAgent { get; private set; }
    /// <summary>查询字符串（不含 ?）。</summary>
    public string? QueryString { get; private set; }
    /// <summary>请求体（JSON，敏感键已脱敏，超长截断）。</summary>
    public string? RequestBody { get; private set; }

    private AuditLog() { }

    /// <summary>
    /// 补充 HTTP 请求详情（仅限创建时一次性填充，保持 append-only 语义）。
    /// </summary>
    public void WithHttpDetails(string? method, int? statusCode, long? elapsedMs,
        string? userAgent, string? queryString, string? requestBody)
    {
        Method = method;
        StatusCode = statusCode;
        ElapsedMs = elapsedMs;
        UserAgent = TruncateClean(userAgent, 300);
        QueryString = TruncateClean(queryString, 500);
        RequestBody = TruncateClean(requestBody, 4000);
    }

    private static string? TruncateClean(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value.Trim() : value[..max].Trim() + "…";

    public static AuditLog Create(string action, string entity, string actor, string detail,
        string? entityId = null, string? ip = null, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new DomainRuleException("审计操作类型不能为空。");
        if (string.IsNullOrWhiteSpace(entity))
            throw new DomainRuleException("审计作用对象不能为空。");
        if (string.IsNullOrWhiteSpace(actor))
            throw new DomainRuleException("审计操作者不能为空。");

        return new AuditLog
        {
            Id = id ?? Guid.CreateVersion7(),
            Action = action.Trim(),
            Entity = entity.Trim(),
            EntityId = string.IsNullOrWhiteSpace(entityId) ? null : entityId.Trim(),
            Actor = actor.Trim(),
            Ip = string.IsNullOrWhiteSpace(ip) ? null : ip.Trim(),
            Detail = detail?.Trim() ?? "",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }
}
