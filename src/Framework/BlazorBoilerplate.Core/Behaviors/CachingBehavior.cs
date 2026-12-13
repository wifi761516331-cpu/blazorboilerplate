namespace BlazorBoilerplate.Core;

/// <summary>
/// Query 缓存 Behavior：未注册 ICacheProvider 时直通；只缓存 Query，不缓存 Command。
/// 注册顺序必须位于 AuthorizationBehavior 之后，避免缓存命中绕过授权。
/// </summary>
public sealed class CachingBehavior<TRequest, TResult>(
    ICacheProvider? provider = null,
    ICacheKeyPolicy? keyPolicy = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (provider is null || keyPolicy is null || !IsQuery())
            return await next(ct);

        var key = keyPolicy.BuildKey(request);
        var expiration = keyPolicy.GetExpiration(request);
        return await provider.GetOrCreateAsync(key, token => next(token), expiration, ct);
    }

    private static bool IsQuery()
    {
        var type = typeof(TRequest);
        if (type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>)))
            return true;
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IQuery<>);
    }
}
