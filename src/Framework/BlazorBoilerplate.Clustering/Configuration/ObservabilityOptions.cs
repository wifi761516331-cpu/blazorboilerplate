namespace BlazorBoilerplate.Clustering;

/// <summary>OpenTelemetry 分布式链路追踪与指标配置项（配置节：Observability）。</summary>
public sealed class ObservabilityOptions
{
    public const string SectionName = "Observability";

    /// <summary>是否启用 OpenTelemetry 采集与 OTLP 导出（未配置 OtlpEndpoint 且未设环境变量时自动静默）。</summary>
    public bool Enabled { get; set; }

    /// <summary>服务名称（显示在 Aspire Dashboard / Jaeger / SkyWalking 服务拓扑中）；留空则使用宿主默认名。</summary>
    public string? ServiceName { get; set; }

    /// <summary>OTLP 接收端点（如 http://infra-aspire-dashboard:18889）；留空时回退读取 OTEL_EXPORTER_OTLP_ENDPOINT。</summary>
    public string? OtlpEndpoint { get; set; }
}
