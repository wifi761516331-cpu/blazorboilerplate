using System.Collections.Immutable;

namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 一次请求执行的通用上下文：只承载技术元数据，生命周期与一次请求执行范围一致。
/// <para>约束：不含用户模型、不含租户模型、不含业务实体、不绑定 HttpContext。</para>
/// <para>身份字段不可变；<see cref="Tags"/> 仅供 Behavior/诊断在执行期间写入技术观测值
/// （如重试次数、事件轮次），不得放业务数据。</para>
/// </summary>
public sealed class RequestContext
{
    private static readonly AsyncLocal<RequestContext?> Ambient = new();

    private RequestContext(Type requestType, Guid requestId, string correlationId, int depth, RequestContext? parent)
    {
        RequestType = requestType;
        RequestId = requestId;
        CorrelationId = correlationId;
        Depth = depth;
        Parent = parent;
        StartedAtUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>当前异步流中的上下文；无活动请求时为 null。AsyncLocal 只存放不可变引用，嵌套语义见 <see cref="CreateRoot"/> 与 <see cref="CreateChild"/>。</summary>
    public static RequestContext? Current => Ambient.Value;

    /// <summary>
    /// 设置当前异步流的上下文。仅供 RequestContextBehavior 与高级扩展使用；
    /// 使用方一般应通过 <c>AddSmartCqrsRequestContext</c> 让框架自动管理。
    /// </summary>
    public static void SetCurrent(RequestContext? context) => Ambient.Value = context;

    /// <summary>创建根上下文（无父级）。</summary>
    public static RequestContext CreateRoot(Type requestType, string? correlationId = null) =>
        new(requestType, Guid.CreateVersion7(), correlationId ?? Guid.CreateVersion7().ToString(), 0, null);

    /// <summary>
    /// 创建子上下文：嵌套 Dispatcher 调用时继承父级 RequestId/CorrelationId，Depth 加一，
    /// 可通过 <see cref="Parent"/> 追溯完整调用链；子上下文写入 Tags 不影响父级。
    /// </summary>
    public static RequestContext CreateChild(Type requestType, RequestContext parent) =>
        new(requestType, parent.RequestId, parent.CorrelationId, parent.Depth + 1, parent)
        {
            // 子上下文共享父级标签的不可变引用；写入时 SetTag 采用 copy-on-write，不影响父级。
            Tags = parent.Tags
        };

    /// <summary>请求类型。</summary>
    public Type RequestType { get; }

    /// <summary>本次请求执行的唯一标识（根上下文生成，嵌套子上下文继承）。</summary>
    public Guid RequestId { get; }

    /// <summary>关联标识：用于把一次外部调用触发的全部嵌套请求串起来。</summary>
    public string CorrelationId { get; }

    /// <summary>UTC 开始时间。</summary>
    public DateTimeOffset StartedAtUtc { get; }

    /// <summary>嵌套深度：根请求为 0，每层嵌套 Dispatcher 调用加一。</summary>
    public int Depth { get; }

    /// <summary>父级上下文（嵌套调用时），根请求为 null。</summary>
    public RequestContext? Parent { get; }

    /// <summary>执行期间可写的技术观测标签（重试次数、事件轮次等）；不含业务与敏感数据。</summary>
    public ImmutableDictionary<string, object?> Tags { get; private set; } =
        ImmutableDictionary<string, object?>.Empty.WithComparers(StringComparer.Ordinal);

    /// <summary>写入一个技术观测标签（仅限框架与扩展组件使用）。</summary>
    public void SetTag(string key, object? value) => Tags = Tags.SetItem(key, value);

    /// <summary>是否根上下文。</summary>
    public bool IsRoot => Depth == 0;

    /// <summary>执行耗时。</summary>
    public TimeSpan Elapsed => DateTimeOffset.UtcNow - StartedAtUtc;
}

/// <summary>请求上下文访问器：由 <c>AddSmartCqrsRequestContext</c> 注册，供诊断与自定义 Behavior 读取。</summary>
public interface IRequestContextAccessor
{
    /// <summary>当前异步流的请求上下文；未启用请求上下文扩展或非请求执行期间为 null。</summary>
    RequestContext? Current { get; }
}

/// <summary>默认访问器实现：读取 AsyncLocal 流动值，Singleton 安全（无自身可变状态）。</summary>
public sealed class RequestContextAccessor : IRequestContextAccessor
{
    public RequestContext? Current => RequestContext.Current;
}
