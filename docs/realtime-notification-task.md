# 实时通知能力平台化（SignalR + 可插拔投递通道）· 实施任务书

> 目标：把"向在线用户实时推送通知"做成框架层平台能力，任何模块**零 SignalR 代码**即可推送，
> 零依赖 `Platform.Notifications` 模块；同时投递通道**可插拔**——SignalR 只是内置的一种，
> 加 Email / Sms / Webhook / 企业微信等新通道 = 实现接口 + 注册，不改枚举、不改数据库迁移。
> **新增模块（如 B 模块）既能直接推送，也能贡献自己的通道扩展新通讯方式，全程不写 SignalR。**
>
> 决策前提（已确认）：
> 1. 底层能力 = **SignalR 实时推送**（铃铛即时响、前端即时提示），不是轮询。
> 2. **不持久化**：底层无数据库、无 DbContext、无消息表；`notifications.db` 与已读状态留在 `Platform.Notifications` 模块。
> 3. **可扩展 = 投递通道可插拔**（对齐文件存储 `IFileStore` + Local/S3 + Router 范式）：
>    契约 `INotificationChannel` 为扩展点，`NotificationDispatcher` 按通道名路由，`SignalRChannel` 为内置通道。
> 4. **模块双向零代码接入（本次必做）**：任何模块注入桥接的 `INotificationNotifier` 即可推送（发布方）；
>    也可实现 `INotificationChannel` 并注册到**通道注册表**贡献新通道（扩展方），模块卸载时按 `moduleId` 自动摘除。
>    这是用户明确需求："新增 B 模块需要 signalr，不用写 signalr，就能引用并扩展新的通讯功能"。
> 5. **本次范围**：交付扩展点 + 路由器 + 注册表 + SignalR 内置通道 + 模块双向接入示例；
>    Email / Sms / Webhook 的具体适配器留后续（不引入 SMTP / 短信 SDK）。
> 6. 本次交付 = 本任务书；确认后再进入编码实施。

---

## 1. 架构总览

### 1.1 三层职责

| 层 | 程序集 | 职责 |
|---|---|---|
| 契约 | `BlazorBoilerplate.Abstractions.Notifications` | `INotificationChannel`（扩展点）、`INotificationNotifier`（发布门面）、`INotificationChannelRegistry`（模块注册/注销通道）、`NotificationMessage` / `NotificationTargets` DTO；**必须在 ALC 白名单程序集**，保证类型身份单一 |
| 实现 | `BlazorBoilerplate.NotificationDelivery`（新建，框架层独立项目） | `SignalRChannel`（内置通道）、`NotificationDispatcher`（按通道名路由）、`NotificationChannelRegistry`（按 moduleId 记账的通道注册表）、`NotificationHub`、`AddNotificationDelivery(config)`；宿主静态引用 |
| 持久化/管理 | `Platform.Notifications`（现有模块，保留账本） | `notifications.db` 的 `Notification` / `NotificationChannel` 聚合、已读管理、OData 查询、管理 UI、顶栏铃铛；**发送时额外调用底层 notifier 推送** |
| 任意业务模块（含新增 B 模块） | 各自模块程序集 | **发布方**：注入 `INotificationNotifier` 直接推送；**扩展方**：实现 `INotificationChannel` + 用 `INotificationChannelRegistry` 注册自有通道；两端都零 SignalR 代码、零依赖通知模块 |

### 1.2 关键边界（务必遵守）

- **底层零持久化**：`BlazorBoilerplate.NotificationDelivery` 不引用 Persistence、不含任何 DbContext/迁移/表。
  它只做一件事：把 `NotificationMessage` 交给注册的投递通道（内置 SignalR）推给指定用户连接。
- **通道配置归模块**：某渠道是否启用、投递目标是什么，留在各自模块的账本里（通知模块的 `NotificationChannel` 表，
  或 B 模块自己的配置）。底层只认"通道名 + 载荷"，不读任何配置库。
- **账本归模块**：发一条通知的完整语义 = ① 模块写自己的 `notifications.db`（已有 `CreateNotificationCommand`）
  ② 模块调 `INotificationNotifier.NotifyAsync(...)` 推在线用户。两步都在模块内完成，底层不知道账本存在。
- **模块零 SignalR 代码**：新增 B 模块要实时通知，注入桥接的 `INotificationNotifier` 即可推送（发布方）；
  要扩展新通讯方式，实现 `INotificationChannel` 并注册即可（扩展方）。两端都不引用通知模块、不写 SignalR、不碰 Hub。
- **模块通道随模块生灭**：模块贡献的通道实例活在模块 ALC 里，注册表按 `moduleId` 记账；
  卸载时宿主按 `moduleId` 摘除通道实例，避免旧 ALC 被宿主单例钉住（对齐 `IChannelBus.UnsubscribeModule`）。

### 1.3 依赖方向（严禁反向）

```
Host.Api ──静态引用──> BlazorBoilerplate.NotificationDelivery ──> Abstractions
   │                          │
   │ AddSmartModules()        │ AddNotificationDelivery() + app.MapHub<NotificationHub>()
   │ AddNotificationDelivery()       │ + AddNotificationChannel<T>()  ← 宿主级扩展点
   ▼                          ▼
ModuleRuntime ──BridgeHostServices──> 模块容器
                                        │ 桥接 3 个单例（均为 Abstractions 契约）：
                                        │   INotificationNotifier       ← 发布方注入即推送
                                        │   INotificationChannelRegistry ← 扩展方注册自有通道
                                        │   （Hub/IHubContext 不桥接）
                                        ▼
                    ┌───────────────────┴───────────────────┐
                    ▼                                       ▼
       Platform.Notifications（账本+UI+推送）      B 模块 / 其它模块
                                                    ① 注入 notifier 推送
                                                    ② 实现 channel + registry 注册
模块卸载 ──UnloadAsync──> registry.UnregisterModule(moduleId) ──> 摘除该模块全部通道

模块目录禁止出现：BlazorBoilerplate.Abstractions.dll / BlazorBoilerplate.NotificationDelivery.dll /
                  Microsoft.AspNetCore.SignalR.*.dll
（白名单契约 + 宿主框架层依赖，均由根 provider 桥接，模块只认契约类型）
```

### 1.4 关键不变量

- **类型身份单一**：`INotificationChannel` / `INotificationNotifier` / `NotificationMessage` 定义在 `BlazorBoilerplate.Abstractions`，
  已在 `ModuleLoadContext.SharedAssemblies` 白名单内，模块与宿主拿到同一类型，桥接成立。
- **根 provider 桥接**：遵循 2026-12-12 修复结论，宿主注册 `INotificationNotifier` 单例，
  `BridgeHostServices` 桥接给模块；绝不把 HTTP 请求 Scope 的 provider 传进去。
- **Hub 只在 Host.Api**：模块宿主在 API(5100)，`IHubContext` 在 API 侧；Web(5200) 只是前端宿主，不加载业务模块，不放 Hub。
- **可扩展不变量**：发布方**只认 `INotificationNotifier`**，不感知具体通道；加通道不动发布方代码、不动契约。
- **模块通道生命周期不变量**：模块贡献的通道必须带 `moduleId` 注册，卸载时由宿主统一摘除；
  注册表**绝不能**被模块以请求 Scope provider 注册（沿用 12-12 根 provider 结论，避免僵尸实例）。
- **命名遵循架构守卫**：守卫正则 `\bclass\s+\w+(Record|Store)\b` 禁止 `*Store` 类名——本方案类名
  （`SignalRChannel` / `NotificationDispatcher` / `NotificationChannelRegistry` / `NotificationDeliveryOptions`）均合规。

---

## 2. 契约设计（Abstractions）

新建 `src/Framework/BlazorBoilerplate.Abstractions/Notifications/`：

```csharp
namespace BlazorBoilerplate.Abstractions.Notifications;

/// <summary>通知级别（契约层唯一定义，避免跨程序集枚举漂移）。</summary>
public enum NotificationLevel { Info = 0, Success = 1, Warning = 2, Error = 3 }

/// <summary>实时通知载荷（纯数据，无持久化语义）。</summary>
public sealed record NotificationMessage(
    string Title,
    string Content,
    NotificationLevel Level = NotificationLevel.Info,
    string? Category = null,
    string? ActionUrl = null,
    DateTimeOffset OccurredAtUtc = default);

/// <summary>推送目标：全体在线 / 指定用户 / 指定角色。</summary>
public sealed record NotificationTargets(
    bool AllUsers = false,
    IReadOnlyList<string>? UserIds = null,
    IReadOnlyList<string>? Roles = null);

/// <summary>
/// 投递通道扩展点：实现此接口并注册，即成为一种可用通道。
/// Name 为通道唯一标识（"signalr" / "email" / "sms" / "webhook" …），全小写。
/// </summary>
public interface INotificationChannel
{
    string Name { get; }
    /// <summary>投递通知，返回投递数量近似值（如 SignalR 返回命中目标组数）。</summary>
    Task<int> DeliverAsync(NotificationMessage notification, NotificationTargets targets,
        CancellationToken ct = default);
}

/// <summary>发布门面：发布方唯一依赖，按通道名路由到已注册通道。</summary>
public interface INotificationNotifier
{
    /// <param name="channels">指定通道名；null/空 = 使用默认通道（配置 DefaultChannels）。</param>
    /// <returns>各通道投递数之和（近似值）。</returns>
    Task<int> NotifyAsync(NotificationMessage notification, NotificationTargets targets,
        IReadOnlyList<string>? channels = null, CancellationToken ct = default);
}

/// <summary>
/// 通道注册表（扩展方依赖）：模块/宿主据此注册自己的投递通道，按 moduleId 记账，
/// 模块卸载时批量摘除。注册即插即用，无需改宿主代码。
/// </summary>
public interface INotificationChannelRegistry
{
    /// <param name="moduleId">所属模块 Id；宿主内置通道传 null。</param>
    void Register(INotificationChannel channel, string? moduleId = null);

    /// <summary>摘除指定模块注册的全部通道（卸载路径调用）。</summary>
    void UnregisterModule(string moduleId);

    /// <summary>快照当前已注册通道名（供管理界面动态展示，避免硬编码枚举）。</summary>
    IReadOnlyCollection<string> GetChannelNames();
}
```

- `NotificationTargets.UserIds/Roles` 用 `string`：用户 Id / 角色名的表示由调用方与 Hub 的
  `ClaimsPrincipal` 约定，契约不绑定身份模块类型（BB 字符串契约范式）。
- `INotificationChannel` 是本次新增的**核心扩展点**；`INotificationNotifier` 是稳定门面，发布方永不感知通道细节。
- `INotificationChannelRegistry` 是**模块扩展方**的入口：B 模块实现通道后调 `Register(channel, moduleId)` 即插即用；
  `moduleId` 是生命周期记账键，卸载时靠它精确摘除，不误伤其它模块通道。

---

## 3. 平台实现（新建 BlazorBoilerplate.NotificationDelivery）

新建 `src/Framework/BlazorBoilerplate.NotificationDelivery/`（net10.0，引用 Abstractions + SignalR），按下列文件组织：

### 3.1 `NotificationHub.cs`
```csharp
[Authorize]  // JWT Bearer
public sealed class NotificationHub : Hub
{
    // 连接建立时把用户 Id / 角色 映射到 SignalR Group：
    //   - 每个登录用户加入组 "user:{email或userId}"
    //   - 每个角色加入组 "role:{roleName}"
    // OnConnectedAsync 读取 Context.User 的 Claim 完成分组；断线自动清理。
    public override Task OnConnectedAsync();
}
```
分组约定（写进代码注释 + 本文档）：
- 全体：`Clients.All`
- 指定用户：`Clients.Group("user:{id}")`
- 指定角色：`Clients.Group("role:{name}")`

### 3.2 `SignalRChannel.cs`（内置通道，实现 `INotificationChannel`）
- `Name => "signalr"`（常量 `SignalRChannel.ChannelName`）。
- 注入 `IHubContext<NotificationHub>`。
- `DeliverAsync` 按 `targets` 解析目标组，调用 `Clients.Group(...).SendAsync("notificationReceived", notification)`。
- `AllUsers` → `Clients.All`；多个目标组并发 `SendAsync`；返回命中的组数（文档说明"投递数为近似值"）。
- 无在线连接不抛异常，返回 0（实时推送是 best-effort，离线用户靠通知模块账本兜底）。

### 3.3 `NotificationChannelRegistry.cs`（注册表，实现 `INotificationChannelRegistry`）
- 宿主单例，挂在根 provider；内部 `ConcurrentDictionary<string, Entry>`（`OrdinalIgnoreCase`，key = 通道名）。
- `Entry = (INotificationChannel Channel, string? ModuleId)`：记录通道归属模块。
- `Register`：重名抛清晰异常（含已注册方 moduleId），避免模块间通道名冲突静默覆盖。
- `UnregisterModule(moduleId)`：遍历移除所有 `Entry.ModuleId == moduleId` 的通道——**卸载摘除的核心**。
- `GetChannelNames()`：返回当前通道名快照（管理界面动态展示用）。
- 内置 SignalR 通道由 `AddNotificationDelivery` 以 `moduleId = null` 注册（宿主级，不随模块卸载）。

### 3.4 `NotificationDispatcher.cs`（路由器，实现 `INotificationNotifier`）
- 构造注入 `INotificationChannelRegistry`（**同一个单例**）+ `IOptions<NotificationDeliveryOptions>`。
- `NotifyAsync` 每次从注册表读当前通道（支持模块运行中动态注册/卸载摘除，无需重建路由器）：
  - `channels` 为 null/空 → 用 `options.DefaultChannels`（默认 `["signalr"]`）；
  - 逐个解析通道并 `DeliverAsync`，**某通道失败不影响其它通道**（逐个 try/catch 记日志，best-effort 语义）；
  - 指定通道未注册时记 warning 跳过（不抛错，兼容"模块通道尚未加载"）；
  - 汇总返回成功投递数之和。
- **并发安全**：注册表用 `ConcurrentDictionary`，读时取快照迭代；模块注册/卸载与推送可并发，无锁竞争损坏。

### 3.5 `NotificationDeliveryOptions.cs`
```csharp
public sealed class NotificationDeliveryOptions
{
    /// <summary>默认投递通道名，发布方未指定时使用。</summary>
    public string[] DefaultChannels { get; set; } = ["signalr"];
}
```
配置节 `BlazorBoilerplate:NotificationDelivery`。

### 3.6 `NotificationDeliveryServiceCollectionExtensions.cs`
```csharp
public static IServiceCollection AddNotificationDelivery(this IServiceCollection services,
    IConfiguration? config = null);

/// <summary>宿主级扩展点：注册一种投递通道（moduleId=null，不随模块卸载）。</summary>
public static IServiceCollection AddNotificationChannel<T>(this IServiceCollection services)
    where T : class, INotificationChannel;
```
- `AddNotificationDelivery`：
  - `services.AddSignalR()`；
  - 绑定 `NotificationDeliveryOptions`（`config?.GetSection("BlazorBoilerplate:NotificationDelivery")`）；
  - `TryAddSingleton<INotificationChannelRegistry, NotificationChannelRegistry>()`（**注册表单例**）；
  - `TryAddSingleton<INotificationNotifier, NotificationDispatcher>()`；
  - 注册内置 `SignalRChannel`（singleton，供 `AddNotificationChannel` 收集后由 `AddNotificationDelivery` 末尾统一 `registry.Register(signalRChannel, moduleId: null)`）。
- `AddNotificationChannel<T>`：`TryAddEnumerable(ServiceDescriptor.Singleton<INotificationChannel, T>())`，
  **去重且不去错**（避免同一通道被注册两次导致重复投递）；宿主级通道在 `AddNotificationDelivery` 完成注册后写入注册表。
- 模块运行期贡献通道**不走这个方法**，而是注入 `INotificationChannelRegistry.Register(channel, moduleId)`（见 §7.2）。

### 3.7 csproj 依赖
- `ProjectReference` → `BlazorBoilerplate.Abstractions`。
- `FrameworkReference Microsoft.AspNetCore.App`（SignalR 服务端在共享框架内，无需 NuGet）。
- 前端 SignalR **JS 客户端**用 CDN 或随宿主静态资源（见 §5.5）。

### 3.8 入 sln
沿用文件存储项目的手动挂接方式（GUID 取未用编号），挂到 solution folder `Framework`，
检查 `NestedProjects` 无孤儿引用/重名 folder（避免 MSB5004/5023）。

---

## 4. 宿主接线

### 4.1 Host.Api（Program.cs）
```csharp
builder.Services.AddNotificationDelivery(builder.Configuration);   // SignalR + 注册表 + Dispatcher + 内置 SignalRChannel
// 宿主级通道（可选）：builder.Services.AddNotificationChannel<WebhookChannel>();
...
app.MapHub<NotificationHub>("/hubs/notifications");         // Hub 端点受 JWT [Authorize] 保护
```
- Hub 握手 GET 需带 access token（见 §5.2）。

### 4.2 ModuleRuntimeHost.BridgeHostServices
新增两行（对齐 IFileStore，**显式类型判断**，避免被推断为 object）：
```csharp
if (hostProvider.GetService(typeof(INotificationNotifier)) is INotificationNotifier notifier)
    moduleServices.AddSingleton(notifier);
if (hostProvider.GetService(typeof(INotificationChannelRegistry)) is INotificationChannelRegistry channelRegistry)
    moduleServices.AddSingleton(channelRegistry);
```
- `using BlazorBoilerplate.Abstractions.Notifications;`
- 桥接 **两个契约**：`INotificationNotifier`（发布方用）+ `INotificationChannelRegistry`（扩展方用）。
- Hub / `IHubContext` **不桥接**——模块不碰 SignalR。
- 契约已在白名单，模块目录不放实现 dll；均来自根 provider（遵循 12-12 结论）。

### 4.3 卸载路径挂钩（模块通道自动摘除）
在 `ModuleRuntimeHost.UnloadAsync` 的 `_channelBus?.UnsubscribeModule(id);`（第 430 行）旁新增：
```csharp
_hostServices?.GetService(typeof(INotificationChannelRegistry)) is INotificationChannelRegistry reg
    && reg.UnregisterModule(id);
```
- `ModuleRuntimeHost` 已有 `_channelBus` 字段，按同模式增加对注册表的引用（由 `SetRootServices` 或构造注入的根 provider 解析）。
- 必须在 `loaded.Instance.DisposeAsync()` **之后**、`_parked[...]` 之前摘除，确保模块实例已停、通道不再被投递。
- 与 `IChannelBus.UnsubscribeModule` 同位置同语义，复用同一套卸载生命周期。

### 4.4 Web 宿主（Program.cs）
- **不放 Hub**；只需让前端能连到 API 的 Hub。
- 若走同源代理（推荐，见 §5.2 方案 A），Web 侧加 SignalR 反向代理端点 `/hubs/notifications`。

---

## 5. 前端实时接入（关键难点）

两种方案，**推荐方案 A**（同源、沿用 BFF 认证、无 CORS）。

### 5.1 认证链路现状（已核实）
- Web 宿主 Cookie 内含 `sf_access`（JWT access token）等 claim。
- BFF 代理 `/api/{**path}` 转发时注入 `Authorization: Bearer {token}`，并做 2 分钟无感刷新。
- API 用 JWT Bearer 认证。
- SignalR 握手是 HTTP GET，浏览器原生 WebSocket 不能自定义 Header → **token 只能走 query string 或 Cookie**。

### 5.2 方案 A：Web 同源 Hub 代理（推荐）
- Web 宿主新增端点 `MapHubProxy("/hubs/notifications", apiBaseUrl)`：
  握手 GET 时从 `ctx.User` 取 `sf_access`，拼到上游 API Hub URL 的 query `?access_token={token}`；
  随后把 WebSocket/SSE/长轮询帧双向转发。
- 前端只连同源 `/hubs/notifications`，不感知 API 地址、不处理 CORS、token 不出 Cookie 体系。
- token 过期：SignalR 断线重连时重新走代理握手，代理重新注入最新 Cookie token（复用 BFF 刷新逻辑），天然无感。

### 5.3 方案 B：前端直连 API Hub + query token（备选）
- API 加 CORS 允许 Web 源；前端从 Web 拿一个短期 token 端点（BFF 暴露 `/api/realtime-token` 返回当前 access token），
  连 `http://localhost:5100/hubs/notifications?access_token=...`。
- 缺点：多一个 token 暴露面、要配 CORS、token 刷新需前端管理重连——**不推荐，除非代理实现受阻**。

### 5.4 前端客户端形态（双端范式）
- 项目是 Blazor Server/WASM/Auto 三模式；SignalR **JS 客户端**（`@microsoft/signalr`）是唯一双端通吃的方案。
- 用一个宿主级 JS 模块 `notificationHub.js` 封装连接/订阅/重连，暴露 `startHub()` / `onNotification(callback)`。
- Blazor 侧通过 `IJSRuntime` 调用；顶栏铃铛 `TopbarNoticeSlot` 订阅回调，收到后刷新角标 + AntDesign `message` 提示。

### 5.5 JS 客户端依赖获取
- 检查 `wwwroot/lib` 是否已有 `@microsoft/signalr`；无则从 jsdelivr/unpkg 取 `signalr.min.js` 放宿主 `wwwroot/js/`（离线可用优先）。

---

## 6. 通知模块改造（账本不变，加实时推送）

### 6.1 发送链路
`CreateNotificationHandler`（写 `notifications.db`）成功后，追加实时推送：
```csharp
public sealed class CreateNotificationHandler(
    INotificationDbContext db, ISettingsService settings,
    INotificationNotifier notifier) : ICommandHandler<CreateNotificationCommand, Guid>
{
    public async Task<Guid> HandleAsync(CreateNotificationCommand command, CancellationToken ct = default)
    {
        // 1. 既有：写账本
        var notification = Notification.Create(...);
        db.Notifications.Add(notification);
        await db.SaveChangesAsync(ct);

        // 2. 新增：实时推送（best-effort，不因推送失败回滚账本）
        try
        {
            await notifier.NotifyAsync(
                new NotificationMessage(notification.Title, notification.Content,
                    MapLevel(notification.Level), category: notification.Channel),
                new NotificationTargets(AllUsers: true), ct);
        }
        catch (Exception ex) { /* 记日志，不影响账本 */ }

        return notification.Id;
    }
}
```
- 未指定通道 → 走默认通道（`signalr`），模块无需知道通道名。
- 推送失败**不影响账本**（实时是增强、持久化才是主）。

### 6.2 顶栏铃铛
- `TopbarNoticeSlot.razor.cs`：`OnInitializedAsync` 里启动 hub 订阅；
  收到 `notificationReceived` → 刷新列表 + 角标 + AntDesign 提示。
- 保留定时轮询作为**兜底**（连接未建立/离线重连间隙），频率可降到 60s。

### 6.3 枚举处理
- `NotificationLevel` 以契约层为准；模块 Domain 的同名枚举改为别名/映射，避免序列化枚举值漂移。

---

## 7. 示范：发通知 + 加新通道

### 7.1 其它模块发实时通知（发布方视角）
```csharp
public sealed class SomeHandler(INotificationNotifier notifier) : ICommandHandler<...>
{
    public async Task HandleAsync(..., CancellationToken ct)
    {
        await notifier.NotifyAsync(
            new NotificationMessage("任务告警", "任务 X 执行失败", NotificationLevel.Warning,
                actionUrl: "/tasks"),
            new NotificationTargets(UserIds: ["admin@local"]), ct);   // 默认 signalr 通道
    }
}
```
零依赖通知模块、零数据库操作——这就是"底层通知能力"的落点。

### 7.2 B 模块自带通道：扩展一种新通讯方式（本次必做能力）
场景：新增 B 模块（如"企业微信通知模块"），要把通知发到企业微信机器人——**全程不写 SignalR、不改宿主、不改通知模块**。

```csharp
// ① B 模块内实现通道契约（类型在白名单 Abstractions，宿主与模块类型身份一致）
public sealed class WeComChannel(IWeComClient client) : INotificationChannel
{
    public const string ChannelName = "wecom";
    public string Name => ChannelName;
    public async Task<int> DeliverAsync(NotificationMessage n, NotificationTargets t, CancellationToken ct)
    {
        await client.SendAsync(n.Title, n.Content, ct);
        return 1;
    }
}

// ② B 模块启动时用桥接的注册表注册（moduleId = 自己的模块 Id）
public sealed class BModuleStartup(ModuleContext ctx, INotificationChannelRegistry registry)
    : IModuleStartup
{
    public Task ConfigureServices(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<WeComChannel>();
        return Task.CompletedTask;
    }
    public Task StartAsync(IServiceProvider sp, CancellationToken ct)
    {
        // moduleId 用于生命周期记账：卸载时宿主按它精确摘除本模块的通道
        registry.Register(sp.GetRequiredService<WeComChannel>(), ctx.Descriptor.Manifest.Id);
        return Task.CompletedTask;
    }
}
// 卸载：宿主 UnloadAsync 自动调 registry.UnregisterModule(ctx...Id)，无需 B 模块写任何清理代码。

// ③ 任意模块发布时指定新通道（或不指定走默认 signalr）
await notifier.NotifyAsync(n, t, channels: ["signalr", "wecom"], ct);
```

**B 模块做了什么**：实现 1 个接口 + 启动注册 1 行 + 发布时可选指定通道名。
**B 模块没做什么**：不引用 SignalR、不碰 Hub、不改宿主 Program.cs、不改通知模块、不改数据库。
**卸载时**：宿主 `UnloadAsync` 按 `moduleId` 摘除通道，旧 ALC 不被钉住（对齐 `IChannelBus.UnsubscribeModule`）。

### 7.3 宿主级通道（可选，与模块通道机制相同）
宿主想全局加 Webhook 通道：`builder.Services.AddNotificationChannel<WebhookChannel>()`，
`moduleId=null`（不随任何模块卸载）。两种注册方式共用同一注册表与路由器。

加通道 = 实现接口 + 注册 + 可选指定，**不改契约、不改发布方、不改数据库**。

---

## 8. 配置与部署核查

- `appsettings.json`（Host.Api）：
  ```json
  "BlazorBoilerplate": {
    "NotificationDelivery": { "DefaultChannels": ["signalr"] }
  }
  ```
- `scripts/deploy_modules.py`：不改（NotificationDelivery 是宿主框架层依赖，不进模块目录）。
- 复查部署后模块目录无 `BlazorBoilerplate.NotificationDelivery.dll` / `SignalR` / `Abstractions` 私有副本。

---

## 9. 测试矩阵

| 场景 | 测试方式 | 验收 |
|---|---|---|
| 通道路由 | 单元（fake `INotificationChannel` × 2 + Registry + Dispatcher） | 指定通道只调用对应通道；未指定走默认；指定未注册通道跳过不抛错 |
| 通道隔离 | 单元：一个通道 DeliverAsync 抛异常 | 其它通道仍投递、Dispatcher 不抛出、返回数正确 |
| **注册表动态注册/摘除** | 单元：`Register(ch,"B")` → 路由可见 → `UnregisterModule("B")` → 路由不可见 | 按 moduleId 精确摘除，不误伤其它模块/宿主通道 |
| **重名冲突** | 单元：两模块注册同名通道 | 抛清晰异常（含已注册方 moduleId），不静默覆盖 |
| **并发注册与投递** | 单元：并发 Register + NotifyAsync | ConcurrentDictionary 无损坏，读快照一致 |
| 契约持久化隔离 | 架构守卫 / 引用检查 | `BlazorBoilerplate.NotificationDelivery` 不引用 Persistence、无 DbContext/迁移 |
| SignalR 通道 | 单元（stub `IHubContext`） | 按 targets 解析到正确组、无连接返回 0 不抛错 |
| Hub 认证 | 集成：匿名握手 401、带 token 握手 200 | `[Authorize]` 生效 |
| **模块自带通道端到端** | 装一个测试 B 模块（自带 fake 通道）→ 发通知命中 → 卸载 → 不再命中 | 零 SignalR 代码、卸载后通道被摘除、无 ALC 钉住 |
| 端到端推送 | 浏览器两个会话：A 发通知 → B 铃铛即时响 | 无需刷新、角标实时 +1 |
| 断线重连 | 刷新页面/杀连接后重连 | 重连后能继续收到推送，token 无感刷新 |
| 无回退 | 原有通知 CRUD/列表/OData/渠道配置 | 全部 200，账本行为不变 |
| 全量 | 现有测试 | 98/98 不回退（Cqrs 70 + Rbac 16 + FileStorage 12） |

---

## 10. 实施顺序

1. 新建 `BlazorBoilerplate.NotificationDelivery` 项目并入 sln（手动挂接，校验 NestedProjects）。
2. Abstractions 加 `Notifications/` 契约（`INotificationChannel` / `INotificationNotifier` / `INotificationChannelRegistry` / `NotificationMessage` / `NotificationTargets` / `NotificationLevel`）。
3. 实现 `NotificationHub` + `SignalRChannel` + `NotificationChannelRegistry` + `NotificationDispatcher` + `NotificationDeliveryOptions` + `AddNotificationDelivery` / `AddNotificationChannel<T>`。
4. 编译框架层项目确认 0 错误。
5. Host.Api 注册 + `MapHub`；`BridgeHostServices` 桥接 `INotificationNotifier` + `INotificationChannelRegistry`；`UnloadAsync` 加 `UnregisterModule(id)` 挂接。
6. Web 宿主：方案 A 同源 Hub 代理 + JS 客户端 + 顶铃铛接入（先 Server 模式验证，再 WASM）。
7. 通知模块：`CreateNotificationHandler` 加推送、铃铛订阅、枚举统一。
8. 测试模块自带通道：用一个测试 B 模块验证注册→命中→卸载摘除（可放 Tests 或临时模块）。
9. 全量编译 → 单测（含通道路由/隔离/注册表并发与摘除）→ 部署 → 重启双宿主 → 端到端推送验证（两会话 + 模块自带通道）。
10. 回填本任务书实施结果与踩坑。

---

## 11. 验收清单

- [ ] 全量编译 0 错误；测试 98/98 不回退（+ 新增 NotificationDelivery 通道路由/注册表单测）。
- [ ] 底层项目零持久化依赖（无 DbContext/迁移/表）。
- [ ] 任意模块注入 `INotificationNotifier` 即可推送，零依赖通知模块、零 SignalR 代码。
- [ ] **新增 B 模块实现 `INotificationChannel` + registry 注册即扩展新通道，不改宿主/通知模块/数据库**。
- [ ] **模块卸载自动摘除其通道（按 moduleId），不误伤其它通道，无 ALC 钉住**。
- [ ] 多通道并发投递、单通道失败不影响其它通道；同名通道冲突有清晰异常。
- [ ] 浏览器两会话：一端发通知、另一端铃铛即时响应，无需刷新。
- [ ] 匿名握手 401、登录握手 200；断线重连与 token 无感刷新正常。
- [ ] 模块目录无共享契约/实现/SignalR 私有 dll 副本。
- [ ] 通知账本（CRUD/列表/OData/渠道配置/已读）行为完全不变。

---

## 12. 本次已纳入 vs 后续演进

**本次已纳入**：
- 扩展点 `INotificationChannel` + 路由器 `NotificationDispatcher` + 注册表 `INotificationChannelRegistry`（含按 moduleId 摘除）。
- SignalR 内置通道 + 模块双向零代码接入（发布方注入即可推；扩展方实现通道 + 注册即可扩展）。
- 桥接两个契约给模块、卸载路径挂钩、注册表并发安全与重名冲突检测。

**后续演进（本次不做，留待有真实需求时）**：
1. **真实通道适配器**：Email（SMTP）/ Sms（短信网关）/ Webhook / 企业微信的具体 `DeliverAsync` 实现，
   会引入 SDK / HTTP 客户端依赖。本次只提供机制 + 测试用 fake 通道，不引入这些依赖。
2. **通知模块渠道枚举字符串化**：`NotificationChannel.Type` 当前是硬编码枚举 `ChannelType { Email, Sms, Webhook }`
   ——这是"不可扩展"的旧根源。彻底改造需：新增迁移把 `Type` int 列转 string（`0→"email"` 等），
   管理界面下拉项改为从 `registry.GetChannelNames()` 动态获取（而非枚举常量）。
   本次不动它——模块自带通道走独立注册表，与这个旧账本枚举互不阻塞：
   B 模块自带通道**无需**在通知模块渠道表里加行即可工作。

---

## 13. 风险与开放项

- **离线用户**：底层不持久化，离线用户收不到实时通知——靠通知模块账本 + 上线后轮询兜底。这是"底层无状态"决策的必然代价，已确认接受。
- **SignalR 代理复杂度**：方案 A 的 WebSocket 双向代理是本任务最大技术风险；若实现受阻，降级方案 B（直连 API + query token），需补 CORS 与 token 刷新。
- **投递语义**：`NotifyAsync` 返回的是近似投递数（SignalR 无精确连接数），多通道汇总仅用于日志/观测，不作业务依据。
- **规模**：单机 `IHubContext` 内存广播足够；未来多实例需 Redis backplane（本次不做，文档注明）。
- **用户标识约定**：`UserIds/Roles` 用字符串，Hub 分组依赖 claim 名称一致（登录签发的 email/role），实施时以实际 claim 为准，必要时加映射委托。

---

## 14. 实施结果（2026-12-13 已完工）

### 14.1 交付清单
- **新契约**（`BlazorBoilerplate.Abstractions/Notifications/`）：`NotificationLevel` / `NotificationMessage` / `NotificationTargets`（合并在 `NotificationContracts.cs`）、`INotificationChannel`、`INotificationNotifier`、`INotificationChannelRegistry`。
- **新框架项目** `BlazorBoilerplate.NotificationDelivery`（sln GUID `...000C`）：`NotificationHub`（`[Authorize]`，按 `NameIdentifier`/`Email`/`Role` claim 分组）、`SignalRChannel`（`Clients.All` + `user:`/`role:` 组，best-effort）、`NotificationChannelRegistry`（`ConcurrentDictionary`，按 moduleId 记账、重名冲突检测）、`NotificationDispatcher`（动态读注册表、单通道失败隔离）、`NotificationDeliveryOptions`、`AddNotificationDelivery` / `AddNotificationChannel<T>`。**零 DbContext / 零持久化 / 零迁移**。
- **API 宿主**：`AddNotificationDelivery` + `app.MapHub<NotificationHub>("/hubs/notifications")`；`AppBearerHandler` 增加 `?access_token=` query 解析（SignalR 握手 GET 无法设自定义 Header）；`appsettings.json` 加 `BlazorBoilerplate:NotificationDelivery.DefaultChannels=["signalr"]`。
- **模块桥接**：`BridgeHostServices` 桥接 `INotificationNotifier` + `INotificationChannelRegistry`（均来自根 provider）；`UnloadAsync` 在 `UnsubscribeModule` 旁加 `RootServices.GetService(INotificationChannelRegistry).UnregisterModule(id)`，模块自带通道随卸载摘除。
- **Web 前端**：`HubProxyEndpoints.MapHubProxy`（同源 `/hubs/notifications/{**path}` + 裸路径双映射，Cookie token 注入 + 无感刷新）；`wwwroot/js/signalr.min.js`（8.0.7，本地离线）+ `notificationHub.js`（DotNet 桥接、自动重连）；`App.razor` 引入；通知模块 `TopbarNoticeSlot` 订阅实时推送（60s 轮询兜底）。
- **通知模块**：`CreateNotificationHandler` 写账本后 best-effort 调 notifier（失败不回滚）；载荷带真实 `OccurredAtUtc = notification.CreatedAtUtc`；Domain/契约两个同名 `NotificationLevel` 用别名 + `(int)` 强转映射，不改持久化枚举。

### 14.2 关键实施调整（相对本任务书原设计）
1. **前端传输改用强制 LongPolling，未做 WebSocket 双向代理**：JS 用 `withTransport(LongPolling)`，Web 代理只转发普通 HTTP GET/POST/DELETE，规避了 §5.2 WebSocket 代理的最大风险点，BFF token 注入逻辑完全复用。代价：实时性略低于 WebSocket，铃铛场景足够。
2. **Hub 代理需双路由映射**：`{**path}` 模式匹配不到裸路径 `/hubs/notifications?id=...`（LongPolling 的 poll/connect GET），曾返回 400；改为同时 Map 带参和裸路径，共用同一 handler。
3. **注册表宿主通道改由构造注入**：`NotificationChannelRegistry(ILogger, IEnumerable<INotificationChannel>?)` 构造时以 `moduleId=null` 注册宿主级通道，避免依赖 IHostedService 启动时序。
4. **Dispatcher 注入具体类**：`NotificationDispatcher` 依赖具体 `NotificationChannelRegistry`（读内部快照/Resolve），`INotificationChannelRegistry` 接口仅暴露给模块做注册/注销，不污染白名单契约。

### 14.3 验证结果
- 全量编译 **0 错误**；测试 **114/114**（Cqrs 70 + Rbac 16 + FileStorage 12 + 新增 NotificationDelivery 16）。
- **Hub 认证**：匿名握手 401、带 token 握手 200。
- **端到端推送（两条链路均通过）**：① 直连 API：SignalR 长轮询握手 → 创建通知 → 订阅连接收到 `notificationReceived`，标题匹配、载荷完整；② 经 Web 同源代理：Cookie 登录 → 同源 negotiate/poll → 创建通知 → 收到推送，全程零 CORS、token 不出 Cookie。
- **装卸回归**：notifications 卸载 404 → 重载 200；重载后推送仍正常（signalr 宿主通道 `moduleId=null`，不被 `UnregisterModule` 误伤）；list/channels 200 无回退。
- 模块目录无 `Abstractions` / `NotificationDelivery` / SignalR 私有 dll 副本；宿主日志无 `ObjectDisposedException` / 未注册 / 类型身份异常。

### 14.4 模块双向零代码接入（最终形态）
- **发布方**：任意模块注入 `INotificationNotifier`，`NotifyAsync(new NotificationMessage(...), targets)` 即可推送，零依赖通知模块、零 SignalR 代码。
- **扩展方**：任意模块实现 `INotificationChannel`（类型在白名单），启动时 `registry.Register(new XxxChannel(), ctx.Descriptor.Manifest.Id)`，发布时 `channels: ["signalr","xxx"]` 即扩展新通讯；卸载时宿主按 moduleId 自动摘除，无需模块写清理代码。路由/摘除/重名冲突/并发均由 16 个单测覆盖。
