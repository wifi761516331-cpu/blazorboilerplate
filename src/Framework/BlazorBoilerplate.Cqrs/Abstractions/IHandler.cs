namespace BlazorBoilerplate.Cqrs;

/// <summary>所有 Handler 的公共标记（Command / Query / Notification / Domain Event）。</summary>
public interface IHandler;

/// <summary>带请求与结果类型的通用 Handler 抽象，具体 Handler 接口由此派生。</summary>
public interface IHandler<in TRequest, TResult> : IHandler
{
    Task<TResult> HandleAsync(TRequest request, CancellationToken ct = default);
}
