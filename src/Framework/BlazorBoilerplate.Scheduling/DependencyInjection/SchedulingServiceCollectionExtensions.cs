using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Scheduling.Jobs;

namespace BlazorBoilerplate.Scheduling;

/// <summary>平台调度服务注册：作业注册表 + 执行器 + 调度引擎 + 内置通用作业（moduleId=__platform__）。</summary>
public static class SchedulingServiceCollectionExtensions
{
    /// <summary>
    /// 注册平台调度能力。零持久化：作业结果由调用方自行持久化（参考 Platform.Tasks）。
    /// 模块运行期贡献作业不走这里——注入 ITaskJobRegistry.Register(job, moduleId, cron)。
    /// </summary>
    public static IServiceCollection AddSmartScheduling(this IServiceCollection services, IConfiguration? configuration = null)
    {
        // 注册表延迟构造：工厂内完成平台内置作业注册（模块卸载摘除对 __platform__ 免疫）
        services.TryAddSingleton<ITaskJobRegistry>(sp =>
        {
            var registry = new TaskJobRegistry(sp.GetRequiredService<ILogger<TaskJobRegistry>>());
            registry.Register(new HeartbeatJob(), SchedulingConstants.PlatformModuleId);
            registry.Register(new HttpWebhookJob(), SchedulingConstants.PlatformModuleId);
            registry.Register(new SystemHealthJob(), SchedulingConstants.PlatformModuleId);
            return registry;
        });
        services.TryAddSingleton<ITaskRunner, TaskRunner>();
        services.AddHostedService<SchedulerEngine>();

        // 配置节供引擎热读（未配置时用 SchedulingOptions 默认值）
        if (configuration is not null)
            services.Configure<SchedulingOptions>(configuration.GetSection(SchedulingOptions.SectionName));
        return services;
    }
}
