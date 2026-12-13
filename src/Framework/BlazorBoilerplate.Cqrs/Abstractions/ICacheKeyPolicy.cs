namespace BlazorBoilerplate.Cqrs;

/// <summary>缓存 Key 与 TTL 策略：Key 至少包含请求类型和稳定参数摘要，不含租户信息。</summary>
public interface ICacheKeyPolicy
{
    string BuildKey(object request);

    TimeSpan? GetExpiration(object request);
}
