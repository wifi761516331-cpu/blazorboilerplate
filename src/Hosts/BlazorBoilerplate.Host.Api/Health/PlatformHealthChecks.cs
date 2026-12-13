using Microsoft.Extensions.Diagnostics.HealthChecks;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.ModuleRuntime;
using BlazorBoilerplate.Persistence;

namespace BlazorBoilerplate.Host.Api.Health;

/// <summary>数据库就绪探针：验证当前已安装配置的数据库连接是否可用。</summary>
public sealed class DatabaseHealthCheck(SetupService setup) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var state = setup.GetState();
        if (!state.Installed)
            return HealthCheckResult.Degraded("系统尚未完成安装向导");

        try
        {
            await using var db = new PlatformDbContext(
                DbOptionsFactory.Create(state.Provider, state.ConnectionString, setup.DataDirectory));
            var ok = await db.Database.CanConnectAsync(ct);
            return ok
                ? HealthCheckResult.Healthy($"数据库连接正常（{state.Provider}）")
                : HealthCheckResult.Unhealthy($"数据库无法连接（{state.Provider}）");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("数据库健康检查异常", ex);
        }
    }
}

/// <summary>模块运行时就绪探针：核心模块失败返回 Unhealthy，可选模块失败返回 Degraded。</summary>
public sealed class ModuleRuntimeHealthCheck(ModuleRuntimeHost runtime) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var failedEssential = runtime.Catalog.Modules
            .Where(m => m.Manifest.IsEssential && m.State == ModuleState.Failed)
            .Select(m => m.Manifest.Id)
            .ToArray();

        if (failedEssential.Length > 0)
            return Task.FromResult(HealthCheckResult.Unhealthy(
                $"核心模块加载失败：{string.Join(", ", failedEssential)}"));

        var failedOptional = runtime.Catalog.Modules
            .Where(m => !m.Manifest.IsEssential && m.State == ModuleState.Failed)
            .Select(m => m.Manifest.Id)
            .ToArray();

        if (failedOptional.Length > 0)
            return Task.FromResult(HealthCheckResult.Degraded(
                $"部分可选模块加载失败：{string.Join(", ", failedOptional)}"));

        return Task.FromResult(HealthCheckResult.Healthy(
            $"已加载 {runtime.Loaded.Count} 个模块"));
    }
}

