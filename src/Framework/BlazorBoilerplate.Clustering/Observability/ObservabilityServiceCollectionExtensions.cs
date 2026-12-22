using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace BlazorBoilerplate.Clustering;

/// <summary>OpenTelemetry 分布式链路追踪、指标与结构化日志统一注册入口。</summary>
public static class ObservabilityServiceCollectionExtensions
{
    /// <summary>
    /// 注册 OpenTelemetry（Tracing + Metrics + OTLP 导出）：
    /// - 自动采集 ASP.NET Core 入站请求（过滤 /health/* 探针噪声）、HttpClient 跨服务出站调用；
    /// - 自动采集 CAP 分布式事件（DotNetCore.CAP）与平台集群操作（BlazorBoilerplate.Clustering：分布式锁/幂等）；
    /// - 以 Pod 名作为 <c>service.instance.id</c>，在 Aspire Dashboard / Jaeger / SkyWalking 中一眼定位具体副本。
    /// </summary>
    public static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        string defaultServiceName)
    {
        var section = configuration.GetSection(ObservabilityOptions.SectionName);
        services.Configure<ObservabilityOptions>(section);

        var options = section.Get<ObservabilityOptions>() ?? new ObservabilityOptions();
        var explicitEnabled = section["Enabled"];
        if (string.Equals(explicitEnabled, "false", StringComparison.OrdinalIgnoreCase))
            return services;

        var envEndpoint = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]
            ?? Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        var endpoint = !string.IsNullOrWhiteSpace(options.OtlpEndpoint) ? options.OtlpEndpoint : envEndpoint;

        if (!options.Enabled && string.IsNullOrWhiteSpace(endpoint))
            return services;

        var serviceName = !string.IsNullOrWhiteSpace(options.ServiceName)
            ? options.ServiceName
            : configuration["OTEL_SERVICE_NAME"] ?? defaultServiceName;

        var otel = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    serviceName: serviceName,
                    serviceInstanceId: Environment.MachineName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(asp =>
                    {
                        asp.RecordException = true;
                        asp.Filter = ctx =>
                        {
                            var path = ctx.Request.Path.Value;
                            return path is null
                                || (!path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/_content", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/_modules/assets", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/cap", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
                                    && !path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase)
                                    && !path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase));
                        };
                    })
                    .AddHttpClientInstrumentation(http => http.RecordException = true)
                    .AddSource("DotNetCore.CAP")
                    .AddSource(ClusteringDiagnostics.ActivitySourceName);

                if (Uri.TryCreate(endpoint, UriKind.Absolute, out var otlpUri))
                    tracing.AddOtlpExporter(o => o.Endpoint = otlpUri);
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                if (Uri.TryCreate(endpoint, UriKind.Absolute, out var otlpUri))
                    metrics.AddOtlpExporter(o => o.Endpoint = otlpUri);
            });

        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var logOtlpUri))
        {
            otel.WithLogging(
                logging => logging.AddOtlpExporter(o => o.Endpoint = logOtlpUri),
                options =>
                {
                    // OTLP 默认把 {OriginalFormat} 模板写入 LogRecord.Body（如「{Name}」），
                    // 真实参数仅作为 attributes 导出，Aspire Dashboard 等面板便显示未替换的占位符；
                    // 开启后导出格式化后的实际文本作为日志正文，同时保留模板与结构化参数。
                    options.IncludeFormattedMessage = true;
                });
        }

        return services;
    }
}
