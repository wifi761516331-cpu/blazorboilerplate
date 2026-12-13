namespace BlazorBoilerplate.Core;

/// <summary>
/// 所有请求（Command / Query）的公共标记：二者共用同一套 Pipeline。
/// </summary>
/// <typeparam name="TResult">请求执行结果类型。</typeparam>
public interface IRequest<TResult>;

/// <summary>
/// 命令标记：改变系统状态，无业务返回值。
/// 语义上等价于 <see cref="ICommand{TResult}"/> 的 <see cref="Unit"/> 特化，
/// 因此无返回值命令同样经过完整 Pipeline（含事务）。
/// </summary>
public interface ICommand : ICommand<Unit>;

/// <summary>
/// 命令标记：改变系统状态并返回 <typeparamref name="TResult"/>。
/// </summary>
public interface ICommand<TResult> : IRequest<TResult>;

/// <summary>
/// 查询标记：只读、无副作用，返回 <typeparamref name="TResult"/>。
/// </summary>
public interface IQuery<TResult> : IRequest<TResult>;
