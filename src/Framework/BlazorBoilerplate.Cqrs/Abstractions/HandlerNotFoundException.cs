namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 调度时找不到请求对应的 Handler。消息中包含请求与期望 Handler 类型，便于定位注册遗漏。
/// </summary>
public sealed class HandlerNotFoundException : InvalidOperationException
{
    public HandlerNotFoundException(Type requestType, Type handlerType)
        : base($"未找到处理 {requestType.FullName} 的 {handlerType.FullName} 实现。" +
               "请确认已调用 AddSmartCqrs 扫描 Handler 所在程序集，" +
               "且 Handler 为非抽象的具体类。")
    {
        RequestType = requestType;
        HandlerType = handlerType;
    }

    /// <summary>无法调度的请求类型。</summary>
    public Type RequestType { get; }

    /// <summary>期望的 Handler 接口类型。</summary>
    public Type HandlerType { get; }
}
