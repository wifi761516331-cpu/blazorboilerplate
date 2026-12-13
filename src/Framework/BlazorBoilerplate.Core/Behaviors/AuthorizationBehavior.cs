namespace BlazorBoilerplate.Core;

/// <summary>授权 Behavior：未注册 IAuthorizationService 时直通；授权失败抛异常并终止请求。</summary>
public sealed class AuthorizationBehavior<TRequest, TResult>(IAuthorizationService? authorizationService = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (authorizationService is not null)
            await authorizationService.AuthorizeAsync(request, ct);

        return await next(ct);
    }
}
