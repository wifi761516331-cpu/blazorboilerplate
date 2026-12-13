# BlazorBoilerplate.Core

通用、轻量、业务无关的 CQRS / Mediator 基础框架（任务书 V2.0）。只提供请求抽象、调度、Pipeline、进程内事件、事务协调与可选扩展的通用接口；不绑定业务模型、ORM、缓存、认证或日志实现。

## 1. 项目结构与依赖边界

```text
BlazorBoilerplate.Core/
├── Abstractions/            IDispatcher / IRequest / ICommand / IQuery / INotification
│                            IHandler / IPipelineBehavior / ITransaction / ITransactionManager
│                            ICacheProvider / ICacheKeyPolicy / IAuthorizationService
│                            IAuditWriter / IIdempotencyStore / IRetryPolicy
│   └── Internal/            Unit / RequestFingerprint
├── Dispatching/             Dispatcher（Command / Query / Notification / Domain Event）
├── Pipeline/                PipelineBuilder / PipelineDelegate
├── Behaviors/               Logging / Transaction / Authorization / Caching / Audit / Idempotency / Retry
├── Events/                  IDomainEvent / IDomainEventHandler / IAggregateRoot
│                            IDomainEventCollector / DomainEventCollector / DomainEventDispatchOptions
└── DependencyInjection/     AddSmartCqrs + 六项可选扩展注册入口
```

- TargetFramework：`net10.0`；LangVersion：`latest`；Nullable：`enable`；ImplicitUsings：`enable`。
- NuGet 依赖（仅两项）：`Microsoft.Extensions.DependencyInjection.Abstractions 10.0.0`、`Microsoft.Extensions.Logging.Abstractions 10.0.0`。
- 核心项目**不引用** EF Core / Dapper / Redis / SQL Client / MongoDB / ASP.NET Core Authorization / 任何业务项目 / 租户实现。`tests/BlazorBoilerplate.Core.Tests/CqrsDependencyBoundaryTests.cs` 自动校验依赖边界。

## 2. 核心 API

```csharp
public interface IDispatcher
{
    Task SendAsync<TCommand>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand;

    Task<TResult> SendAsync<TCommand, TResult>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand<TResult>;

    Task<TResult> QueryAsync<TQuery, TResult>(TQuery query, CancellationToken ct = default)
        where TQuery : IQuery<TResult>;

    Task DispatchAsync<TEvent>(TEvent domainEvent, CancellationToken ct = default)
        where TEvent : IDomainEvent;

    Task PublishAsync<TNotification>(TNotification notification, CancellationToken ct = default)
        where TNotification : INotification;
}
```

- `ICommand` 语义等价于 `ICommand<Unit>`，无返回值命令也经过完整 Pipeline。
- `IQuery<TResult>` 只读；`INotification` 一次发布扇出给多个 Handler。
- `IHandler` / `IHandler<TRequest,TResult>` 是所有 Handler 的公共标记。
- 未注册 Handler 抛 `HandlerNotFoundException`，消息与 `HandlerType` 均包含可诊断信息。
- Dispatcher 不创建 Scope、不长期缓存 Scoped Handler、不含业务逻辑。

使用示例：

```csharp
public sealed record CreateOrderCommand(Guid Id, string No) : ICommand;

public sealed class CreateOrderHandler(IOrderStore store) : ICommandHandler<CreateOrderCommand>
{
    public Task HandleAsync(CreateOrderCommand cmd, CancellationToken ct = default) =>
        store.AddAsync(cmd, ct);
}

await dispatcher.SendAsync(new CreateOrderCommand(Guid.NewGuid(), "NO-1"), ct);

public sealed record OrderCreated(Guid Id) : IDomainEvent
{
    public DateTimeOffset OccurredOnUtc { get; } = DateTimeOffset.UtcNow;
}

await dispatcher.DispatchAsync(new OrderCreated(id), ct);
await dispatcher.PublishAsync(new OrderNotification(id), ct);
```

## 3. DI 注册

### 3.1 兼容既有调用

```csharp
services.AddSmartCqrs(
    typeof(MyModule).Assembly,
    typeof(IMyDbContext).Assembly); // Application 程序集必须一并传入，否则漏掉 Handler
```

注册内容：Dispatcher、`IDomainEventDispatcher`、日志 Behavior、事务 Behavior（无实现时直通）、Handler / DomainEventHandler / NotificationHandler 扫描。

### 3.2 V2.0 推荐入口（固定 Behavior 顺序）

```csharp
services.AddSmartCqrs(options =>
{
    options.HandlerAssemblies.Add(typeof(MyModule).Assembly);
    options.HandlerAssemblies.Add(typeof(IMyDbContext).Assembly);
    options.UseRequestContext = true;   // 请求执行上下文（AsyncLocal 流动）
    options.UseDiagnostics = true;      // 诊断观察者扩展点
    options.UseRetry = true;
    options.UseIdempotency = true;
    options.UseAuthorization = true;
    options.UseAuditing = true;
    options.UseCaching = true;
    options.UseTransactions = true;
    options.ValidateRegistrations = true; // 注册阶段立即校验（严格模式再加 ValidationStrict = true）
});
```

也可单独调用 `AddSmartCqrsRequestContext()` / `AddSmartCqrsDiagnostics()` / `AddSmartCqrsRetry()` / `AddSmartCqrsIdempotency()` / `AddSmartCqrsAuthorization()` / `AddSmartCqrsAuditing()` / `AddSmartCqrsCaching()` / `AddSmartCqrsTransaction(s)`。此时按调用顺序入链；推荐使用 `AddSmartCqrs(options => ...)` 以避免顺序错误。

注册后可随时执行一次校验（不构建容器，直接分析 ServiceDescriptor）：

```csharp
var report = services.ValidateSmartCqrsRegistrations(o => o.Strict = true);
// 严格模式有错时抛 CqrsRegistrationException；宽松模式缺失只记入 report.Warnings
```

事务的 EF Core 适配器仍由使用方提供：

```csharp
services.AddSmartCqrsEntityFramework(); // BlazorBoilerplate.Persistence，注册 ITransactionManager
```

## 4. Pipeline 顺序

规则固定：**先注册的 Behavior 位于最外层**；由 `PipelineBuilder` 反向组装 delegate 链，与容器实现无关。Behavior 必须调用 `next(ct)` 才继续；异常默认向外传播，不在核心层静默吞掉。

V2.0 推荐顺序（由外向内）：

```text
RequestContext（可选，UseRequestContext）
  └── Diagnostics（可选，UseDiagnostics）
        └── Logging
              └── Retry
                    └── Idempotency
                          └── Authorization
                                └── Audit
                                      └── Caching
                                            └── Transaction
                                                  └── Command/Query Handler
                                                        └── Aggregate Event Collection
                                                              └── Domain Event Dispatch
```

- Query 的 Transaction / Retry / Idempotency 行为自动直通或按策略处理。
- Authorization 必须先于 Caching，避免缓存命中绕过授权。
- Retry 必须位于 Transaction 外层，每次尝试重建事务与事件状态。
- `HandlerStarted` 诊断事件由 Dispatcher 在 Handler 真正执行前（管线最内层）发布，因此必然晚于 RequestStarted。
- `PipelineTests.cs` 验证注册顺序、`V2ExtensionTests.cs` 验证关键嵌套语义。

## 5. Domain Event 与 Aggregate 事件收集

进程内、同步、按 DI 注册顺序执行；默认 **Fail-Fast**：任一 Handler 失败立即停止并向上抛出，处于 Command 事务内时触发回滚。

两种模式：

1. **显式派发（兼容旧代码）**：Handler 内直接 `await dispatcher.DispatchAsync(evt, ct)`。
2. **Collector 模式（V2.0 推荐）**：Handler 只向 `IDomainEventCollector` 登记事件，`TransactionBehavior` 在 Commit 前统一收集派发。

Collector 协调流程：

```text
Begin → Handler（登记事件） → Collector.Collect()
      → 第 N 轮同步派发（事件 Handler 可产生新事件）
      → Collector.Remove(本轮事件)
      → 若仍有事件则进入第 N+1 轮（默认上限 10）
      → Commit
```

- 失败时不移除事件，事务回滚；`RetryBehavior` 每次尝试开始时调用 `Collector.Clear()`，避免复用已污染状态。
- 数据库回滚不等于 CLR 对象状态回滚；重试/失败后应建立干净工作单元。
- 核心不扫描 EF Core DbContext；使用方实现 `IDomainEventCollector` 从自己的 UnitOfWork / ChangeTracker 提取 Aggregate。
- `IAggregateRoot` 只暴露 `DomainEvents` 与 `ClearDomainEvents()`；框架自带 `DomainEventCollector` 供无 ORM 场景使用。

## 6. 事务协调

核心抽象 `ITransaction`：`BeginAsync` / `CommitAsync` / `RollbackAsync`；`ITransactionManager : ITransaction` 额外提供 `IsActive` 用于避免嵌套。

Command 成功路径：`Begin → Handler → Collector 派发 → Commit`。失败路径：`Begin → 任意步骤失败 → Rollback(CancellationToken.None) → 原始异常继续传播`。回滚本身失败时用 `AggregateException` 同时保留业务异常与回滚异常。

边界限制：

- 没有注册 `ITransactionManager` 时，事务 Behavior 直通，不提供虚假保证。
- 不承诺跨数据库、跨服务分布式事务。
- 不回滚邮件、HTTP、外部消息等不可回滚副作用。
- 缓存失效等提交后操作应在 Commit 成功后执行；无 Outbox 时不宣称与数据库严格原子。

## 7. 六项可选扩展

| 能力 | 注册入口 | 使用方必须提供 | 默认行为 |
|---|---|---|---|
| 事务 | `AddSmartCqrsTransaction(s)` | `ITransactionManager` 实现 | 未注册则直通 |
| 授权 | `AddSmartCqrsAuthorization()` | `IAuthorizationService` | 未注册则直通；失败抛异常终止 |
| 缓存 | `AddSmartCqrsCaching()` | `ICacheProvider`（`ICacheKeyPolicy` 可选覆盖） | 只缓存 Query；Key=请求类型+稳定参数摘要；默认 1 分钟 |
| 审计 | `AddSmartCqrsAuditing()` | `IAuditWriter` | 未注册则直通；写入失败默认抛 `AggregateException`，可配 `AuditOptions.FailureStrategy` |
| 幂等 | `AddSmartCqrsIdempotency()` | `IIdempotencyStore`（原子占位） | 仅对 `IIdempotentRequest` 生效；冲突/超时抛 `IdempotencyConflictException` |
| 重试 | `AddSmartCqrsRetry()` | `IRetryPolicy` | 未注册则直通；`ExponentialRetryPolicy` 默认不重试任何异常 |

关键约束：

- 缓存 Key 不含 TenantId（当前无租户能力）；不得因缓存命中绕过授权。
- 审计不默认序列化完整 Request；`RequestFingerprint` 会过滤 password/token/secret 等敏感字段。
- 幂等存储必须原子占位；同 Key 不同 RequestHash 拒绝；Processing 超时明确冲突；进程中断后的恢复由存储状态机负责。
- 自动重试默认不重试 Command、不重试取消；每次尝试必须新建事务/工作单元，不复用 ORM 跟踪状态与 Aggregate 事件。
- 不确定结果（数据库已提交但客户端未收到响应）需结合幂等处理，框架不宣称 exactly-once。

接口签名见 `Abstractions/` 目录 XML 注释。

## 8. 取消、异常与可观测性

- `CancellationToken` 从 Dispatcher 传到 Behavior 与 Handler；取消正常传播，不转换为业务失败。
- 核心层不定义业务错误码；业务拒绝由使用方转换为 HTTP 响应。
- `LoggingPipelineBehavior` 记录 Request 类型、Handler 阶段、异常类型与耗时，不记录完整 Request 内容。

## 9. 测试

`tests/BlazorBoilerplate.Core.Tests`（70 用例）覆盖：

- Dispatcher：Command / Query / Notification / 缺 Handler / 取消令牌 / 空请求。
- Pipeline：注册顺序、短路、异常传播。
- Domain Event：扇出顺序、Fail-Fast、Collector 多轮派发、最大轮次回滚、事件 Handler 注册顺序稳定。
- 事务：成功提交、失败回滚、提交失败传播并回滚、已有事务不嵌套、Query 不开事务、SQLite 真实三写全提交/全回滚。
- 扩展：缓存命中/未命中、授权先于缓存、审计成功/失败/写入失败策略、幂等重复/哈希冲突/并发占位、重试次数与每次新事务、重试后事件不重复派发、取消不重试。
- 并发：并发请求各自解析 Handler（Transient 不共享）、Scoped Collector 每 Scope 干净状态、并发请求独立上下文。
- 注册校验：重复 Handler、缺失 Handler（严格/宽松）、重复扫描去重、显式注册冲突、注册清单元数据。
- 请求上下文：嵌套子上下文继承、请求结束还原、并发隔离、Tag 写入不影响父级、CorrelationId 提供者。
- 诊断：事件序列、失败事件、观察者异常 Swallow/Throw 策略、不携带 Request 载荷。
- 依赖边界：核心项目与源码不引用具体基础设施或业务实现。

命令：

```bash
dotnet test tests/BlazorBoilerplate.Core.Tests/BlazorBoilerplate.Core.Tests.csproj -c Debug
```

基准：

```bash
dotnet run -c Release --project tests/BlazorBoilerplate.Core.Benchmarks
# 结果见 tests/BlazorBoilerplate.Core.Benchmarks/BENCHMARKS.md
```

## 10. 与原有 API 的不兼容变更

1. `IDispatcher` 新增 `PublishAsync<TNotification>`；自定义实现者需补实现（仓库内仅 `Dispatcher` 实现）。
2. `ICommandHandler<T,TResult>` / `IQueryHandler<T,TResult>` 现派生自 `IHandler<TRequest,TResult>`，方法签名加 `new` 以满足接口隐藏规则；调用方源码不变。
3. `ITransactionManager` 现派生自 `ITransaction`；实现类需同时满足两个接口（方法签名相同）。
4. `AggregateRoot<TId>` 显式实现 `IAggregateRoot.DomainEvents`；既有 `DomainEvents` / `ClearEvents()` 保持可用。

其余公开 API 与行为保持兼容；未注册的实现均保持直通。

## 11. 未实现事项与已知限制

- 不提供 Redis / MemoryCache / EF Core 等具体适配器包（本仓库的 `BlazorBoilerplate.Persistence` 是**使用方适配器**，不属于核心包）。
- 不提供消息队列、分布式事件总线、Outbox、Inbox、Saga、分布式事务、多租户、TenantId / TenantContext。
- 不实现业务权限表、审计表、幂等表或具体重试异常分类；全部由使用方提供。
- 幂等与业务数据若不能共享事务，需要由存储适配器设计状态机与恢复策略。
- 缓存 Key 的“稳定参数摘要”由 `RequestFingerprint` 反射生成，复杂自定义类型建议实现自己的 `ICacheKeyPolicy`。

## 12. 架构成熟度升级（V2.1）

按《架构成熟度升级任务书》完成的增量，全部为兼容性新增：

1. **注册与启动校验（P0）**：`SmartCqrsRegistrationCatalog` 记录扫描清单；`ValidateSmartCqrsRegistrations()`（或 `options.ValidateRegistrations` + `ValidationStrict`）在注册阶段校验 Command/Query 唯一 Handler、缺失 Handler、closed Behavior 泛型约束；错误信息含 Request/Handler 类型、程序集与修复提示。依赖可解析性校验由 `ValidateOnBuild` 承担。
2. **Pipeline 与派发性能（P0）**：域事件派发的 `MakeGenericType`/`GetMethod` 结果按事件类型缓存（仅缓存不可变类型元数据）；`PipelineBuilder` 物化 Behavior 数组；`RegisterCore` 默认注册 Scoped `IDomainEventCollector`（与事务 Scope 匹配，可覆盖）。
3. **生命周期与并发（P0）**：Dispatcher/Collector/Publisher 生命周期明确（见 5/6 节），并发语义有测试兜底；不添加全局锁。
4. **一致性（P0）**：提交失败传播并回滚、重试使用干净事件状态、幂等原子占位与哈希冲突拒绝，均有专项测试。
5. **请求执行上下文（P1）**：`RequestContext`（RequestId/CorrelationId/Depth/技术 Tags）+ `IRequestContextAccessor`；AsyncLocal 只存不可变引用，嵌套调用创建子上下文并继承链路，结束自动还原；不含 UserId/TenantId/HttpContext。
6. **诊断扩展点（P1）**：`ICqrsDiagnosticsObserver` + `CqrsDiagnosticsPublisher`；事件覆盖 RequestStarted/HandlerStarted/DomainEventDispatchStarted/TransactionCommitting/RequestCompleted/RequestFailed；回调异常默认 Swallow（策略可配），事件不含 Request 载荷与敏感数据。
7. **基准（P1）**：`tests/BlazorBoilerplate.Core.Benchmarks` 轻量基准（无第三方依赖），结果与结论见 `BENCHMARKS.md`；未经测量不做进一步微优化。
8. **NuGet 工程化（P2）**：`BlazorBoilerplate.Core.csproj` 补齐 PackageId/Version/Authors/Description/Tags/XML 文档/symbol 包/包内 README；License 与 RepositoryUrl 待仓库正式定版补充。
9. **并发与行为约束（文档化）**：Dispatcher 单实例允许并发；同一 Scope 并发执行由使用方保证（框架不加全局锁）；Domain Event 始终顺序同步派发，不提供并行模式。
