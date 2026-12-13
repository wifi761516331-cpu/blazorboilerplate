namespace BlazorBoilerplate.Cqrs;

/// <summary>审计写入抽象：存储、操作人来源、保留策略均由使用方决定。</summary>
public interface IAuditWriter
{
    Task WriteAsync(AuditEntry entry, CancellationToken ct = default);
}

/// <summary>通用审计条目：不包含完整 Request 内容，避免默认记录敏感数据。</summary>
public sealed class AuditEntry
{
    public required string RequestType { get; init; }

    public DateTimeOffset StartedAtUtc { get; init; }

    public DateTimeOffset FinishedAtUtc { get; init; }

    public TimeSpan Elapsed => FinishedAtUtc - StartedAtUtc;

    public bool Succeeded { get; init; }

    public string? ExceptionType { get; init; }

    public string? FailureMessage { get; init; }

    public IDictionary<string, object?> Metadata { get; init; } = new Dictionary<string, object?>();
}

/// <summary>审计写入失败策略：不允许无声丢弃。</summary>
public enum AuditFailureStrategy
{
    Throw,
    Ignore
}

public sealed class AuditOptions
{
    public AuditFailureStrategy FailureStrategy { get; set; } = AuditFailureStrategy.Throw;
}
