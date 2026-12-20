using System.Diagnostics;

namespace BlazorBoilerplate.Clustering;

/// <summary>集群基础设施 OpenTelemetry 诊断源（分布式锁 / 幂等 / 事件总线）。</summary>
public static class ClusteringDiagnostics
{
    public const string ActivitySourceName = "BlazorBoilerplate.Clustering";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, "1.0.0");
}
