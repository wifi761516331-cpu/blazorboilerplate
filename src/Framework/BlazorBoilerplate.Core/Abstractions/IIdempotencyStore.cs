namespace BlazorBoilerplate.Core;

/// <summary>标记支持幂等执行的 Command；Scope 由调用方提供稳定客户端标识，核心不定义用户/租户模型。</summary>
public interface IIdempotentRequest
{
    string Scope { get; }

    string Key { get; }
}

public enum IdempotencyStatus
{
    Processing,
    Succeeded,
    Failed
}

/// <summary>幂等记录通用模型；具体存储与保留时间由使用方决定。</summary>
public sealed class IdempotencyEntry
{
    public required string Scope { get; init; }

    public required string Key { get; init; }

    public required string RequestType { get; init; }

    public required string RequestHash { get; init; }

    public IdempotencyStatus Status { get; set; } = IdempotencyStatus.Processing;

    public object? Result { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ExpiresAtUtc { get; set; }
}

/// <summary>
/// 幂等存储抽象。实现必须提供原子占位（例如唯一键插入），不得只用“先查再插”作为唯一并发保护。
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>原子占位；false 表示同 Scope+Key 已存在记录。</summary>
    Task<bool> TryAcquireAsync(IdempotencyEntry record, CancellationToken ct = default);

    Task<IdempotencyEntry?> GetAsync(string scope, string key, CancellationToken ct = default);

    Task CompleteAsync(string scope, string key, object? result, CancellationToken ct = default);

    Task FailAsync(string scope, string key, string error, CancellationToken ct = default);
}

public sealed class IdempotencyOptions
{
    /// <summary>占位被并发请求占用时的最长等待时间。</summary>
    public TimeSpan WaitTimeout { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(25);
}

/// <summary>同 Key 不同 RequestHash，或占位超时后的明确冲突异常。</summary>
public sealed class IdempotencyConflictException : Exception
{
    public IdempotencyConflictException(string message) : base(message) { }
}
