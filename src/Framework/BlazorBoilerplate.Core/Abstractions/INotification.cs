namespace BlazorBoilerplate.Core;

/// <summary>
/// 通知（Notification）：一次发布扇出给零或多个处理器，不返回值。
/// 与 Domain Event 的区别：Notification 是 Dispatcher 的一等请求类型；
/// Domain Event 是聚合根产生、在事务提交阶段由 Collector 收集并派发的业务事实。
/// </summary>
public interface INotification;

/// <summary>通知处理器：一个通知可有多个处理器，按 DI 注册顺序同步执行。</summary>
public interface INotificationHandler<in TNotification> : IHandler where TNotification : INotification
{
    Task HandleAsync(TNotification notification, CancellationToken ct = default);
}
