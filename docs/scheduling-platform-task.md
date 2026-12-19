# 定时任务平台化（调度引擎下沉）任务书

> 状态：已完成（实施结果见第 13 节）
> 日期：2026-12-13

## 1. 背景与目标

`Platform.Tasks` 目前把「调度能力」与「任务管理」耦合在一个模块里：`ITaskJob` 契约、作业注册表、
调度循环、超时/重试/防重入全部是模块私有类型。其他模块（B 模块）想定时跑一段自己的逻辑，必须
引用 Tasks 模块程序集或复制代码，违反"平台能力下沉、模块只做业务"的分层原则。

本次把**调度引擎**下沉为平台层（`BlazorBoilerplate.Scheduling`），与文件存储（IFileStore）、
实时通知（INotificationNotifier）同级的平台能力：

- 平台层提供：作业契约、作业注册表、调度引擎（Cron 扫描）、执行器（超时/重试/防重入）。**零持久化**。
- Tasks 模块保留：任务定义、执行历史（TaskRun 账本）、管理 UI；退化为"持久化 + 管理界面"。
- B 模块用法：实现 `ITaskJob` → `registry.Register(job, moduleId, cron)` 即可被引擎按 Cron 触发；
  或注入 `ITaskRunner` 手动执行。模块卸载时自动摘除其注册的全部作业。
- 通用作业归属：心跳、HTTP Webhook、系统资源巡检 → 平台内置；清理执行历史（依赖 tasks.db）→ 留 Tasks 模块。

## 2. 分层与项目

| 层 | 项目 | 内容 |
|---|---|---|
| 契约 | `BlazorBoilerplate.Abstractions`（新增 `Scheduling/`） | `ITaskJob`、`ITaskJobRegistry`、`ITaskRunner`、`TaskJobDescriptor`、`TaskRunRequest`、`TaskExecutionResult`、`ScheduledJobEntry` |
| 实现 | `BlazorBoilerplate.Scheduling`（新框架项目） | `TaskJobRegistry`（并发安全）、`TaskRunner`（超时/重试/防重入）、`SchedulerEngine`（Cron 扫描循环）、内置作业（Heartbeat/HttpWebhook/SystemHealth）、`AddSmartScheduling` |
| 模块 | `Platform.Tasks` | 任务定义/历史持久化、扫描循环（读 tasks.db）、`PurgeTaskRunsJob`、管理 UI |

ALC 约束：`BlazorBoilerplate.Scheduling.dll` 与 Abstractions 一样不进模块目录（宿主静态引用 + 桥接单例）。

## 3. 平台契约（Abstractions/Scheduling/SchedulingContracts.cs）

命名空间统一 `BlazorBoilerplate.Abstractions`（与其他契约保持扁平风格）：

```csharp
public interface ITaskJob
{
    string Name { get; }            // 作业键（唯一，不区分大小写）
    string DisplayName { get; }
    string Description { get; }
    string DefaultPayload { get; }  // 参数 JSON 模板，可为空串
    Task<(bool Success, string Message)> ExecuteAsync(string? payload, CancellationToken ct = default);
}

public interface ITaskJobRegistry
{
    void Register(ITaskJob job, string? moduleId = null, string? cron = null); // 重名抛 InvalidOperationException
    void UnregisterModule(string moduleId);                                    // 模块卸载摘除
    bool Exists(string jobName);
    bool TryGet(string jobName, out ITaskJob? job);
    IReadOnlyList<string> JobNames { get; }
    IReadOnlyList<TaskJobDescriptor> Jobs { get; }
    IReadOnlyList<ScheduledJobEntry> ScheduledJobs { get; }  // 引擎扫描的 cron 注册项
}

public interface ITaskRunner
{
    // trigger 语义（Scheduled/Manual）属调用方；引擎只返回执行结果
    Task<TaskExecutionResult> RunAsync(string jobName, TaskRunRequest request, CancellationToken ct = default);
}

public sealed record TaskRunRequest(string? Payload = null, bool DisallowConcurrent = true,
    int TimeoutSeconds = 600, int MaxRetries = 0);

public sealed record TaskExecutionResult(bool Success, string Message, int Attempt,
    DateTimeOffset StartedAtUtc, DateTimeOffset FinishedAtUtc, int DurationMs, bool SkippedConcurrent = false);

public sealed record ScheduledJobEntry(string JobName, string Cron);
```

设计要点：
- **Trigger 不进平台契约**：手动/定时语义由调用方（Tasks 模块）处理，手防重入撞车时调用方自行抛 `DomainRuleException`。
- `cron` 为 6 段式时按秒级解析（Cronos `CronFormat.IncludeSeconds`），5 段式为分钟级——与 Tasks 模块现有 5 段式兼容。

## 4. 调度引擎（BlazorBoilerplate.Scheduling）

- `TaskJobRegistry`：`ConcurrentDictionary<string, (job, moduleId, cron)>`（OrdinalIgnoreCase）。
- `TaskRunner`：防重入键=JobName（`ConcurrentDictionary`）；`CancellationTokenSource.CreateLinkedTokenSource + CancelAfter`
  单次超时；指数退避重试（2s/4s/…，`MaxRetries` 上限 5）；作业未注册/防重入跳过均返回结果而非抛异常。
- `SchedulerEngine`（BackgroundService）：
  - 每轮从 `IConfiguration["BlazorBoilerplate:Scheduling:ScanIntervalSeconds"]` 热读扫描间隔（默认 30s，下限 1s）；
  - 对比 `registry.ScheduledJobs` 维护 `nextRun` 映射（Cronos 计算下次触发 UTC）；到期即 `ITaskRunner.RunAsync`；
  - 引擎触发的请求使用平台默认策略（超时/重试来自配置节）；执行与调度异常全部隔离记录，不影响其他作业。
- `AddSmartScheduling(IConfiguration?)`：注册注册表/执行器/引擎，并把三个内置通用作业注册进注册表（moduleId=`__platform__`）。

## 5. 宿主接线

- `Host.Api/Program.cs`：`builder.Services.AddSmartScheduling(builder.Configuration);`
- `appsettings.json`：`BlazorBoilerplate:Scheduling` 节（ScanIntervalSeconds / TimeoutSeconds / MaxRetries）。
- `ModuleRuntimeHost`：
  - `BridgeHostServices` 桥接 `ITaskJobRegistry` + `ITaskRunner`（白名单单例，来自宿主根 provider）；
  - `UnloadAsync` 增 `registry.UnregisterModule(id)`（与通道摘除同一位置，防旧 ALC 被钉住）。

## 6. Tasks 模块瘦身

删除：模块内 `ITaskJob`、`TaskJobRegistry`、`ITaskJobRegistry`（Application 副本）、`ITaskScheduler`、
`HeartbeatJob`、`HttpWebhookJob`、`SystemHealthJob`（迁平台）。

保留/改造：
- `PurgeTaskRunsJob`（依赖 TaskDbContext + ISettingsService）留在 `Infrastructure/Services/`，实现平台 `ITaskJob`；
  模块经托管服务 `TaskJobRegistrationHostedService` 在启动时 `registry.Register(..., moduleId)` 贡献。
- `Application/Services/TaskExecutionService`：`ExecuteAsync(task, trigger)` = 组装 `TaskRunRequest` →
  `ITaskRunner.RunAsync` → 结果映射 `TaskRun.Start/Complete` → 写执行历史；Manual 且防重入撞车抛 `DomainRuleException`。
- `TaskSchedulerHostedService`：仍负责读 tasks.db 到期任务 + Cron 下次时间 + MarkRan（持久化语义），执行核心委托执行服务。
- `RunTaskNowHandler` 改注入 `TaskExecutionService`。
- `TaskJobDescriptor`（Application Dtos 副本）删除，统一用 Abstractions 类型。

## 7. B 模块接入范式

```csharp
// 1) 实现平台契约
public sealed class WeComHealthJob : ITaskJob { ... }

// 2) 模块 ConfigureServices 里经桥接的注册表贡献（托管服务，模块卸载自动摘除）
services.AddHostedService(sp => new MyJobRegistrar(
    sp.GetRequiredService<ITaskJobRegistry>(), ctx.Descriptor.Manifest.Id));
// registrar: registry.Register(new WeComHealthJob(), moduleId, cron: "*/30 * * * * *");

// 3) 或只手动触发：注入 ITaskRunner，RunAsync("my-job", new TaskRunRequest(...))
```

平台内置作业（心跳/Webhook/巡检）用 moduleId=`__platform__`，`UnregisterModule` 对其免疫。

## 8. 已知边界

- 引擎单实例内存调度：多实例部署需分布式锁（未来 Redis），当前与现有 Tasks 模块语义一致。
- 平台零持久化：B 模块 cron 作业的执行结果只进日志；要历史记录就写自己的库或用 Tasks 模块任务定义。
- Tasks 模块任务定义（DB）与 B 模块 cron 注册可并存；同 JobName 同时走两条路径时由防重入兜底。

## 9. 测试计划（BlazorBoilerplate.Scheduling.Tests）

注册表：注册/重名冲突/按模块摘除/平台模块免疫/并发注册。执行器：成功/失败重试/超时/未注册作业/防重入跳过/Manual 语义。
引擎：秒级 Cron 触发、到期后 nextRun 推进、失败隔离。

## 10. 文档与命名

- 命名空间扁平 `BlazorBoilerplate.Scheduling`；架构守卫禁 `class *Store` 不受影响。
- 实施结果回填本文第 13 节。

## 11. 验收标准

1. 全量编译 0 错误；全部测试通过（原 114 + 新增调度专项）。
2. 宿主启动：心跳/Webhook/巡检三个平台作业可在 Tasks 管理页新建任务并手动触发成功。
3. 模块装卸：卸载 Tasks 模块后 `purge-task-runs` 从注册表摘除；重载后恢复。
4. B 模块（Sample.Hello 或 Demo）验证桥接服务可用。

## 12. 实施结果（回填）

- 新增 `Abstractions/Scheduling/SchedulingContracts.cs`；新项目 `src/Framework/BlazorBoilerplate.Scheduling`
  （Registry/TaskJobRegistry、Dispatching/SchedulerEngine、Scheduling/TaskRunner、Jobs/{Heartbeat,HttpWebhook,SystemHealth}Job、
  Configuration/SchedulingOptions、DependencyInjection/SchedulingServiceCollectionExtensions），GUID `{A1000001-...000E}`。
- 测试项目 `tests/BlazorBoilerplate.Scheduling.Tests`（GUID `{A1000001-...000F}`）：注册表 7 项、执行器 7 项、引擎 2 项，共 17 项全过。
- Tasks 模块：删除 5 个自有契约/作业文件，新增 `TaskExecutionService`（双路径：请求作用域 DbContext / 工厂库）、
  `TaskJobRegistrationHostedService`；`RunTaskNowHandler`/`TaskSchedulerHostedService` 改走执行服务。
- 宿主：Program.cs `AddSmartScheduling(builder.Configuration)`；appsettings 增 `BlazorBoilerplate:Scheduling`；
  ModuleRuntimeHost 桥接注册表/执行器，卸载时 `UnregisterModule(id)`。
- 平台修复（端到端发现）：SQLite 分支启用 WAL（PRAGMA 持久化）+ busy timeout；新增 `SqliteBusyRetry`
  （WAL BUSY_SNAPSHOT 不走 busy_timeout，应用层短退避重试）；手动触发写历史改走作用域 DbContext
  加入环境事务，消除「环境事务 + 第二连接写库」的自我死锁。
- 验证：全量编译 0 错误；测试 131/131（Cqrs 70 + Rbac 16 + FileStorage 12 + NotificationDelivery 16 + Scheduling 17）；
  13 模块加载正常，/api/tasks/jobs 返回 4 作业（3 平台 + 1 模块贡献）；手动触发 200 并落历史；
  双宿主调度路径（trigger=Scheduled）均正常执行；卸载 tasks 后 /api/tasks/jobs 404、重载恢复且手动触发仍 200。

## 13. 结论

调度能力完成平台化下沉：平台提供「契约 + 注册表 + 引擎 + 执行器」四件套且零持久化，Tasks 模块退化为
任务定义/执行历史的持久化与管理 UI。B 模块实现 `ITaskJob` 并经桥接注册表注册即可获得 Cron 调度、
超时、重试与防重入能力，模块卸载自动摘除，与文件存储/实时通知的平台化范式一致。
