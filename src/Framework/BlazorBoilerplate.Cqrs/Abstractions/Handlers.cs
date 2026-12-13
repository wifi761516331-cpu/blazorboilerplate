namespace BlazorBoilerplate.Cqrs;

/// <summary>处理无返回值的命令。</summary>
public interface ICommandHandler<in TCommand> : IHandler where TCommand : ICommand
{
    /// <summary>执行命令。异常向上抛出，由调用方（通常是控制器）转换为 HTTP 响应。</summary>
    Task HandleAsync(TCommand command, CancellationToken ct = default);
}

/// <summary>处理有返回值的命令。</summary>
public interface ICommandHandler<in TCommand, TResult> : IHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    new Task<TResult> HandleAsync(TCommand command, CancellationToken ct = default);
}

/// <summary>处理查询。查询处理器不应产生任何持久化副作用。</summary>
public interface IQueryHandler<in TQuery, TResult> : IHandler<TQuery, TResult> where TQuery : IQuery<TResult>
{
    new Task<TResult> HandleAsync(TQuery query, CancellationToken ct = default);
}
