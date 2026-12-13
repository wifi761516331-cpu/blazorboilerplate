namespace BlazorBoilerplate.Cqrs;

/// <summary>默认缓存策略：请求类型全名 + 稳定参数摘要；敏感字段由 Fingerprint 过滤。</summary>
public sealed class DefaultCacheKeyPolicy(TimeSpan? defaultExpiration = null) : ICacheKeyPolicy
{
    public string BuildKey(object request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return $"cqrs:query:{request.GetType().FullName}:{RequestFingerprint.Build(request)}";
    }

    public TimeSpan? GetExpiration(object request) => defaultExpiration ?? TimeSpan.FromMinutes(1);
}
