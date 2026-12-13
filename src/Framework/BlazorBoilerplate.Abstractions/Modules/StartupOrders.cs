namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 模块启动装配顺序约定（对齐 nopCommerce / cogo-platform 的 Order 数值语义）。
/// 值越小越先执行；宿主内建阶段留出中间区间，模块可按需插在前后。
/// </summary>
public static class StartupOrders
{
    /// <summary>最早：异常处理、诊断类中间件。</summary>
    public const int Earliest = -2000;

    /// <summary>较早：静态资源、首装门槛之前。</summary>
    public const int Early = -1000;

    /// <summary>默认模块装配点。</summary>
    public const int Default = 0;

    /// <summary>较晚：认证授权之后、终结点之前。</summary>
    public const int Late = 1000;

    /// <summary>最晚：终结点之后收尾。</summary>
    public const int Latest = 2000;
}
