# Smartstore × blazorboilerplate 架构分析与新框架设计

> 分析日期：2026-12-05
> 分析对象：
> - `D:\Github\Smartstore` — Smartstore 6.x（ASP.NET Core 10 电商平台）
> - `E:\ELing\Blazor\blazorboilerplate` — BlazorBoilerplate（.NET 10 模块化单体骨架）
> - 新框架定位：**通用后台管理框架（Blazor 前端）**——开箱即用的后台通用管理能力（用户/角色/权限/菜单/设置/日志/任务/文件/通知/审计），不含任何电商业务域

---

## 一、Smartstore 技术架构

### 1.1 总体形态

基于 ASP.NET Core 10 + EF Core 10 的**模块化单体电商平台**，前端为 MVC/Razor 服务端渲染 + Vue.js 局部交互 + Sass/Bootstrap 主题体系。

### 1.2 解决方案分层

```
src/
├── Smartstore              # 框架内核（与业务无关的基础设施）
│   ├── Engine/             # 引擎：DI 生命周期、类型扫描（ITypeScanner）、
│   │   │                   #   EngineContext 静态门面、Work 上下文
│   │   └── Modularity/     # 模块系统：ModuleCatalog（FrozenDictionary 四路索引：
│   │                       #   系统名/程序集/主题/路径）、ModuleDescriptor、
│   │                       #   ModuleAssemblyLoadContext（ALC 隔离加载）、
│   │                       #   IModule、IModuleConstraint、IProvider、NuGet 引用解析
│   ├── Caching/            # 缓存抽象（内存 + 分布式，请求作用域失效）
│   ├── Events/             # 事件系统（同步/异步事件发布）
│   ├── Scheduling/         # 后台任务调度
│   ├── Templating/         # Liquid 模板引擎（邮件/营销模板）
│   ├── Theming/            # 主题基础设施
│   └── Imaging/Pdf/Json/…  # 成熟的横切能力库
├── Smartstore.Core         # 业务核心（DDD 倾向）
│   ├── Catalog/ Checkout/  # 电商域：商品、结账
│   ├── Common/ Content/    # 通用域、内容域（CMS/媒体）
│   ├── Data/ Migrations/   # 数据访问与迁移
│   └── Platform/           # 平台子系统（按目录聚合）：
│       AI/ Identity/ Localization/ Messaging/ Logging/
│       Modularity/ OutputCache/ Packaging/ Rules/ Search/
│       Security/ Seo/ Stores/ Templating/ Theming/ Widgets/
├── Smartstore.Data         # 数据抽象 + 4 个独立 Provider 项目
│   ├── Smartstore.Data.SqlServer / PostgreSql / MySql / Sqlite
├── Smartstore.Modules      # 可插拔业务模块（17 个）
│   ├── 支付：PayPal / Stripe / AmazonPay / OfflinePayment
│   ├── 配送：Shipping / ShippingByWeight
│   ├── 税收：Tax
│   ├── 认证：Google / Microsoft / Facebook / Apple / Twitter Auth
│   └── 其他：WebApi / Google.Analytics / MerchantCenter / DevTools
└── Smartstore.Web          # 宿主 Web 应用（MVC）
    ├── Themes/Flex*        # 8 个主题（同一 Flex 基主题的继承变体）
    ├── Areas/ Components/  # MVC 区域与 ViewComponents
    └── wwwroot/
```

### 1.3 核心机制亮点

| 机制 | 实现要点 |
|---|---|
| **模块引擎** | `ModuleCatalog` 用 FrozenDictionary 建立系统名/程序集/主题/物理路径四路索引；模块以目录约定 + `module.json` 描述；`ModuleAssemblyLoadContext` 实现程序集隔离；启动时按依赖排序激活 |
| **Provider 模式** | `IProvider`（标记）+ `IConfigurable`（返回配置路由）+ `ProviderManager<T>`（按类型枚举全部实现）；支付/配送/税/认证全部以此扩展，**新增支付渠道零侵入** |
| **主题引擎** | 主题继承（Flex → FlexBlack/FlexBlue…），Sass 变量 + 点选式配置；模块可携带主题 |
| **多店/多语言/多币种** | Store 上下文贯穿请求管道，`StoreModuleConstraint` 可按店铺约束模块可用性 |
| **Rules 引擎** | Platform/Rules 提供声明式规则（购物车折扣、运费规则等） |
| **搜索/SEO** | 内置全文搜索抽象 + SEO 友好路由、slug 管理 |
| **输出缓存** | 全页缓存 + Web Farm 支持 |
| **AI 集成** | Platform/AI 统一接入多家 AI 供应商（文本/图像生成） |
| **部署** | Docker Compose（SqlServer/Postgres 变体）、跨平台 |

### 1.4 Smartstore 优点总结

1. **成熟的 Provider 插件模式** —— 支付/物流/税收等"策略型"扩展点设计极其干净，实现类 + 特性标注即自动被发现、可配置、可按店铺约束。
2. **主题引擎 + 主题继承** —— Sass 变量体系 + Liquid 模板，主题可复用基主题。
3. **丰富的平台子系统沉淀** —— Rules、Search、SEO、OutputCache、Localization、Messaging、Widgets 等经过大规模生产验证。
4. **多数据库 Provider 独立成项目**，抽象与实现分离。
5. **超大而全的电商域模型** —— 商品变体/捆绑/ESD/折扣/优惠券等完整。
6. **工程化成熟** —— Docker、构建脚本、CI、文档、市场生态。

### 1.5 Smartstore 不足（相对新框架目标）

1. 前端为 **MVC + Vue 双栈**，非组件化 Blazor，前后端耦合在宿主内。
2. `Smartstore.Core` 体量巨大，业务域与平台子系统混在一个程序集中，边界靠目录约定而非程序集强制。
3. 模块**不支持运行时热装卸**（加载在启动期完成）。
4. MVC 模式下模块 UI 扩展依赖 Views/Components 约定，前端组件分发能力弱。

---

## 二、blazorboilerplate 技术架构

### 2.1 总体形态

.NET 10 + Bit.BlazorUI 的**前后端分离模块化单体**：ApiHost（后端 :5100）+ WebHost（BFF，:5200，Blazor WASM 前端）。模块以后端程序集 + 前端 RCL **同体打包**，支持运行时装卸（不重启宿主）。

### 2.2 解决方案分层

```
src/
├── BuildingBlocks/
│   ├── ModuleAbstractions      # 纯契约层：IModule / IModuleContext /
│   │                           #   IModuleEndpointBuilder / Provider / NotificationDelivery /
│   │                           #   ScheduleTask / Settings / Database 契约（无实现依赖）
│   ├── ModuleRuntime           # 模块运行时：
│   │   ├── LoadContext/        #   ModuleLoadContext：每模块版本独立可回收 ALC，
│   │   │                       #     四级解析规则（共享白名单 → 宿主版本比对 →
│   │   │                       #     包内私有依赖 → 框架回落），杜绝类型身份分裂
│   │   └── Runtime/            #   ModuleCatalog（installed/staging/quarantine 三区 +
│   │                           #     SHA-256 校验 + 路径穿越防护）、模块状态机
│   │                           #     （Discovered→Verifying→Staging→Installed→Loading
│   │                           #     →Running→Draining→Unloading→…）、
│   │                           #     ModuleLifecycleManager（Start/StopAccepting/
│   │                           #     Drain/Stop/Dispose 五段生命周期）、
│   │                           #     ProviderManager、ScheduleTaskManager、审计日志
│   ├── Domain                  # 领域层（领域原语 + 领域事件）
│   ├── Application             # 应用层
│   ├── Infrastructure          # 基础设施：Caching/ Email/ Events(总线)/ Localization/
│   │                           #   Rules/ S3/ Search/ Sms/ Platform
│   ├── Persistence             # ModuleDbContextBase / ModuleDbMigrator /
│   │                           #   无外键迁移 SQL 生成器 / 审计 SaveChanges 拦截器 /
│   │                           #   领域事件发布拦截器 / 设计时工厂
│   └── Web.Shared              # 前端共享 RCL（布局/组件/ApiClient/OData）
├── Hosts/
│   ├── BlazorBoilerplate.ApiHost   # 后端宿主：Setup 安装向导 / Modules 管理 API /
│   │                               #   Auth / Hubs(实时) / HealthChecks
│   └── BlazorBoilerplate.WebHost   # BFF 前端宿主（Blazor WASM + Bit.BlazorUI）
└── Modules/                    # 业务模块（后端 + Web RCL 成对）
    ├── Identity（必要模块：用户/角色/菜单/租户/权限，5 表）
    ├── Catalog / Cms / Localization / Domains / Attachments / Demo / Higanbana
```

### 2.3 模块系统设计（本项目最精华部分）

**manifest.json 声明式模块描述**（以 Identity 模块为例）：

```json
{
  "id": "identity", "version": "1.0.0",
  "entryAssembly": "…Identity.dll", "entryType": "…IdentityModule",
  "contractVersion": "1.0", "moduleSdkVersion": "1.0",
  "hostCompatibility": ">=1.0.0 <2.0.0",
  "dependencies": [], "displayOrder": 10, "isEssential": true,
  "permissions": ["identity.user.read", …],        // 声明式权限点
  "database": { "enabled": true },
  "frontend": {                                     // 前端 RCL 与后端同体打包
    "assembly": "…Frontend.dll",
    "routes": ["/identity/users", …],
    "menuItems": [{ "text": "用户管理", "route": "…", "icon": "People", "sort": 10 }]
  }
}
```

**关键机制**：

1. **可回收 ALC** —— `ModuleLoadContext` 用共享白名单（平台契约程序集必须回落默认 ALC，保证 `IModule` 等类型单一身份）+ 宿主版本比对 + `AssemblyDependencyResolver` 解析包内私有依赖；卸载时 Drain（15s 排空）→ Unload → `WeakReference` 存活断言。
2. **模块状态机** —— 合法迁移表强约束，管理 API 不得直接改状态；Failed 可隔离（Quarantined）。
3. **nopCommerce 风格加载顺序** —— `dependencies` + `displayOrder` → 确定性拓扑排序；缺失/循环依赖校验 API；依赖失败不阻断其余模块。
4. **包安全** —— staging/quarantine 隔离区、路径穿越防护、契约版本与宿主兼容区间校验、SHA-256 校验、审计日志。
5. **动态端点** —— `ModuleEndpointDataSource`：加载后端点上线、卸载后 404，不重启宿主。
6. **无外键迁移**（ADR-0003）—— 模型不配置关系 + 自定义 MigrationsSqlGenerator，数据完整性由服务层保证，规避多库 FK 差异。
7. **首装向导** —— 未安装时除 setup/localization/health/openapi 外全部 423 → `/setup` 选数据库 → 持久化 → 自动加载模块。
8. **五段式模块生命周期** —— `StartAsync / StopAcceptingAsync / DrainAsync / StopAsync / DisposeAsync`，优雅停机。

### 2.4 blazorboilerplate 优点总结

1. **业界一流的模块运行时**：ALC 热装卸 + 状态机 + 隔离区 + 校验 + 审计，工程严谨度远超一般开源项目。
2. **契约与实现彻底分离**：ModuleAbstractions 零依赖，模块只面向契约编程。
3. **前端与后端同体打包分发**：模块自带页面/菜单/路由/本地化资源，真正"装上就能用"。
4. **声明式 manifest**：权限点、菜单、路由、依赖全部数据化，宿主可统一治理。
5. **DDD 分层 + 程序集级强制**：Domain/Application/Infrastructure/Persistence 各司其职。
6. **前后端分离（BFF + WASM）**，API 优先。
7. **无外键迁移 + 多库支持**（PG/MySQL/SQLServer/SQLite）。
8. **工程化好习惯**：中央包管理（Directory.Packages.props）、ADR 决策记录、ROADMAP 状态跟踪、local 配置不入库。

### 2.5 blazorboilerplate 不足（ROADMAP 自述 + 观察）

1. 认证授权尚未完成（manifest 权限点未真正生效、JWT/Cookie 待做）。
2. 前端路由/组件装配为静态清单，动态前端路由自动发现待办。
3. OData 仅受控子集。
4. 业务域沉淀少（毕竟是骨架），缺少 Smartstore 那种平台子系统（输出缓存、SEO、主题引擎、Rules 产品化程度低）。
5. 模块包签名、远程仓库、升级回滚未完成。

---

## 三、两项目对比与优点取舍

| 维度 | Smartstore | blazorboilerplate | 新框架取舍 |
|---|---|---|---|
| 前端 | MVC + Vue 双栈 | Blazor WASM + BFF + Bit.BlazorUI | **取 BB**：Blazor 组件化 + BFF |
| 后端形态 | 模块化单体（启动期加载） | 模块化单体（**运行时热装卸**） | **取 BB** 的热装卸运行时 |
| 分层 | Core 巨型程序集（目录约定边界） | BuildingBlocks 程序集级强制 | **取 BB** 分层 + Smartstore 的子系统目录组织 |
| 扩展点 | **Provider/IConfigurable 模式**（支付/物流/税） | ProviderManager 契约（较简单） | **取 Smartstore** Provider 模式细化 |
| 主题 | **主题继承 + Liquid + 点选配置** | 无 | **取 Smartstore** 主题引擎理念 |
| 权限 | 数据库权限体系 | **manifest 声明式权限点** | **取 BB** 声明式 + 数据库治理结合 |
| 模块描述 | module.json（较简单） | **manifest.json（依赖/兼容区间/前端/菜单/权限）** | **取 BB** manifest 设计 |
| 数据迁移 | EF 迁移 + Data Provider 独立项目 | **无外键迁移 + ModuleDbMigrator + 多库** | 两者结合：BB 的迁移机制 + Smartstore 的 Provider 项目式多库 |
| 缓存 | **两级缓存 + 输出缓存 + Web Farm** | Caching 目录（基础） | **取 Smartstore** 缓存体系 |
| 搜索/SEO | **内置抽象 + 成熟 SEO** | Search 目录（基础） | 后台管理场景**不需要 SEO**；全文搜索保留为可选内核抽象（用于业务数据检索） |
| 安装体验 | 安装页（MVC） | **首装向导 + 423 门槛 + 多库选择** | **取 BB** |
| 事件 | Events（进程内） | Events + 领域事件拦截器 | **取 BB**（领域事件→总线），保留 Smartstore 语义 |
| 实时通信 | — | Hubs + NotificationDelivery 契约 | **取 BB** |
| 调度 | Scheduling（成熟） | ScheduleTask 契约 | 接口取 BB 契约，实现参考 Smartstore |
| 工程化 | Docker/CI 生态成熟 | 中央包管理 + ADR + 打包脚本 | **合并**：中央包管理 + ADR + Docker |
| 待规避 | Core 臃肿、前端双栈 | 认证未完成、前端路由静态 | 新框架列为首批完成项 |

**一句话结论**：
> **骨架取 blazorboilerplate**（分层、模块运行时、manifest、前端、安装向导、工程化），**血肉取 Smartstore**（Provider 扩展点、主题引擎、缓存/调度/本地化/消息等平台子系统的设计模式与产品化程度、多库 Provider），并补齐两者的短板（动态前端路由、认证授权、模块升级回滚）。**明确不做**：电商域（商品/订单/支付/物流）、面向公众的前台店面（SEO 等）——它们将来作为业务模块构建，不属于本框架。

---

## 四、新框架设计（暂名 `BlazorBoilerplate`）

### 4.0 定位：通用后台管理系统底座

新框架 = **一套可装卸模块的后台管理"底盘"**。装好后即拥有任何一个管理后台都需要的标准能力：

| 能力域 | 开箱即用内容 |
|---|---|
| 认证与会话 | 登录/登出、密码策略、Cookie(BFF) + JWT(API) 双通道、记住我、锁定 |
| 用户与权限 | 用户/角色/权限点（manifest 声明 → 数据库治理）、按角色过滤菜单与按钮 |
| 菜单与导航 | DB 菜单树（可排序/权限过滤/图标），失败回退 manifest |
| 多租户（可选） | 租户隔离开关，默认关闭 |
| 系统设置 | 类型化设置体系（Smartstore Setting 模式），后台可视化编辑 |
| 审计与日志 | 操作审计（谁在何时改了什么）、登录日志、Serilog 结构化日志后台查询 |
| 后台任务 | 定时任务管理（启停/手动触发/执行历史），ScheduleTask 契约 |
| 文件与附件 | 本地/对象存储（S3/MinIO）统一抽象、上传下载、图片处理 |
| 通知与消息 | 邮件/SMS/Webhook Provider、站内通知、SignalR 实时推送 |
| 国际化 | 多语言资源管理、后台切换 |
| 模块管理 | 模块市场 UI：上传/校验/安装/卸载/升级/回滚/审计 |
| 仪表盘 | 首页 Dashboard：卡片组件注册机制，各模块可贡献卡片 |
| 数据字典 | 通用枚举/字典表管理（后台常见需求） |

业务系统（CRM、ERP、内容管理等）在此底座上以**模块**形式开发，只写业务域，不重复造后台轮子。

### 4.1 设计原则

1. **契约先行**：`Abstractions` 层零第三方依赖，模块只依赖契约。
2. **一切皆模块**：平台能力（身份、本地化、消息）本身也是模块，只有极少数 `isEssential`。
3. **程序集强制边界**：分层用程序集表达，不靠目录约定。
4. **热可插拔**：模块可运行时装卸，优雅排空，状态机治理。
5. **C# 全栈 Blazor**：BFF + WASM/SSR 可切换，模块前后端同体打包。
6. **后台管理优先**：内核与内置模块只覆盖"任何管理后台都需要"的通用能力；不含电商等业务域（SEO/购物车/支付等不属于本框架）。
7. **业务模块薄**：业务模块只写 Domain/Service/页面，权限点、菜单、迁移、日志、审计由底座自动承接。

### 4.2 解决方案结构

```
BlazorBoilerplate/
├── Directory.Build.props            # 公共编译设置
├── Directory.Packages.props         # 中央包版本管理（取 BB）
├── global.json                      # SDK 锁定（rollForward）
├── docs/adr/                        # 架构决策记录（取 BB）
├── scripts/
│   ├── build-module.sh|ps1          # 模块打包脚本（manifest + 前后端同体 → zip）
│   └── new-module.sh|ps1            # 模块脚手架生成器
├── deploy/                          # docker-compose（PG/MySQL/SQLite 变体，取 Smartstore）
│
├── src/
│   ├── Framework/                            # ===== 平台内核 =====
│   │   ├── Framework.Abstractions            # 纯契约：IModule / IModuleContext /
│   │   │                                     #   IEndpointBuilder / IProvider<T> /
│   │   │                                     #   IConfigurable / NotificationDelivery / ScheduleTask /
│   │   │                                     #   Settings / Database 契约
│   │   │                                     #   （= BB ModuleAbstractions ∪ Smartstore IProvider）
│   │   ├── Framework.ModuleRuntime           # 模块运行时（= BB ModuleRuntime，全面继承）：
│   │   │                                     #   ModuleLoadContext（四级 ALC 解析）/ 状态机 /
│   │   │                                     #   三区目录（installed/staging/quarantine）/
│   │   │                                     #   拓扑排序 / 五段生命周期 / 审计
│   │   │                                     #   ★新增：模块包签名 + 升级/回滚 + WeakReference 断言
│   │   ├── Framework.Domain                  # 领域原语 + 领域事件（= BB Domain）
│   │   ├── Framework.Application             # 应用层基座（= BB Application）
│   │   ├── Framework.Infrastructure          # 横切设施（= BB Infrastructure ∪ Smartstore Platform 精华）：
│   │   │   ├── Caching                       #   两级缓存 + 请求作用域失效（取 Smartstore）
│   │   │   ├── Events                        #   事件总线 + 领域事件拦截（取 BB）
│   │   │   ├── Auditing                      #   操作审计（谁/何时/改了什么，后台必备）
│   │   │   ├── Messaging                     #   邮件/SMS/Webhook + 站内通知（合并两者）
│   │   │   ├── Localization                  #   多语言资源（合并两者）
│   │   │   ├── Scheduling                    #   后台定时任务（契约 BB、实现参考 Smartstore）
│   │   │   ├── Files                         #   文件存储抽象：本地 / S3 / MinIO（取 BB S3）
│   │   │   ├── Media                         #   图片处理/缩略图（取 Smartstore Imaging）
│   │   │   └── DataDictionary                #   通用数据字典
│   │   │   （全文搜索 Search 为可选抽象，后台按需启用；不做 SEO/输出缓存/电商 Rules）
│   │   ├── Framework.Persistence             # ModuleDbContextBase / ModuleDbMigrator /
│   │   │                                     #   无外键 SQL 生成器 / 审计+领域事件拦截器（取 BB）
│   │   ├── Framework.Data.Providers          # 多库 Provider 独立项目（取 Smartstore 项目式划分）：
│   │   │   ├── Framework.Data.SqlServer
│   │   │   ├── Framework.Data.PostgreSql
│   │   │   ├── Framework.Data.MySql
│   │   │   └── Framework.Data.Sqlite
│   │   ├── Framework.Theming                 # 主题引擎（取 Smartstore）：主题继承 /
│   │   │                                     #   CSS 变量体系 / 点选式配置 /
│   │   │                                     #   ★Blazor 化：主题=RCL 资源包，可被模块携带
│   │   └── Framework.Web.Shared              # 前端共享 RCL：布局/组件库封装/ApiClient/
│   │                                         #   动态路由注册（★解决 BB 静态清单短板）
│   │
│   ├── Hosts/                                # ===== 宿主 =====
│   │   ├── Host.Api                          # 后端宿主：首装向导(423门槛)/模块管理API/
│   │   │                                     #   Auth(JWT+Cookie)/**OpenAPI**/HealthChecks/Hubs
│   │   └── Host.Web                          # BFF 前端宿主（Blazor，Bit.BlazorUI 或 MudBlazor）
│   │                                         #   ★可切换 WASM/Server/SSR(auto) 模式
│   │
│   └── Modules/                              # ===== 内置管理模块（后端 + Web RCL 成对）=====
│       ├── Platform.Identity                 # 【必要】用户/角色/权限/菜单/登录/租户开关
│       │                                     #   ★补齐 BB 短板：登录页、JWT/Cookie、
│       │                                     #   manifest 权限点真正生效、按角色菜单过滤
│       ├── Platform.Settings                 # 【必要】类型化系统设置 + 后台编辑页
│       ├── Platform.Auditing                 # 操作审计 + 登录日志 + 日志查询页
│       ├── Platform.Tasks                    # 定时任务管理（启停/手动触发/执行历史）
│       ├── Platform.Files                    # 附件/文件管理页（上传下载、图片预览）
│       ├── Platform.Notifications            # 站内通知 + 消息渠道配置（邮件/SMS/Webhook）
│       ├── Platform.Localization             # 语言与资源管理页
│       ├── Platform.Dashboard                # 首页仪表盘 + 卡片注册机制
│       ├── Platform.Modules                  # 模块市场 UI（上传/升级/回滚/审计）
│       └── …（业务模块按需添加）
│
└── tests/
    ├── Framework.ModuleRuntime.Tests         # 装卸/状态机/ALC 回收断言
    ├── Architecture.Tests                    # 架构依赖规则测试（层间引用约束）
    └── Modules.*.Tests
```

### 4.3 关键设计决策

#### D1 模块系统（继承 BB 全套 + 增强）

- manifest.json 沿用 BB 字段，**新增**：`frontend.componentAssemblies`（动态路由发现）、`theme`（模块可携带主题变体）、`sign`（签名）。
- 生命周期、状态机、三区目录、拓扑排序、五段停机 → 直接照搬 BB 设计（已被实测验证）。
- 增强：包签名验证（Ed25519）、版本升级 = Drain → Staging 覆盖 → Reload，回滚 = 保留上一版本目录切换符号。

#### D2 Provider 扩展点（取 Smartstore）

```csharp
// Framework.Abstractions
public interface IProvider { }                    // 策略型扩展点标记
public interface IConfigurable                    // 可后台配置
{
    RouteInfo GetConfigurationRoute();            // 模块自带配置页（Blazor 组件路由）
}
public interface IProviderManager<T> where T : IProvider
{
    IReadOnlyList<T> GetAll(ProviderContext ctx); // 支持上下文过滤（如租户、启用状态）
    T LoadBySystemName(string name);
}
```
通用后台框架首批 Provider 抽象：通知渠道（邮件/短信/Webhook）、文件存储后端（本地/S3/MinIO）、AI 网关（可选）。

#### D3 前端（取 BB + 动态化）

- BFF + Blazor，UI 库二选一（BB 已验证 Bit.BlazorUI 10.7，或换 MudBlazor——待定）。
- **后台管理 UI 范式**（取 BB 实测布局）：左侧可搜索导航树 + 右侧详情/列表页（BitNav + BitPivot + BitDialog / DataGrid），统一 CRUD 页面规范与 ApiClient 封装。
- 模块 Web RCL 与后端同体打包；`AdditionalAssemblies` 由 `ModuleFrontendRegistry` 在模块 Loading→Running 时动态注册，**实现前端路由热发现**（BB 待办，作为 v1 目标）。
- 菜单：manifest `menuItems` → 数据库菜单（可排序/权限过滤）→ 前端渲染，DB 失败回退 manifest。

#### D4 数据访问（BB 机制 + Smartstore 组织）

- 每模块独立 DbContext + 独立迁移目录；宿主按模块加载序执行 `ModuleDbMigrator`（幂等、只增不减）。
- 无外键策略（ADR-0003）保留：跨库一致性、迁移简洁，完整性由服务层保证。
- 多库 Provider 独立项目，宿主按安装向导所选 Provider 动态引用。

#### D5 横切能力（取 Smartstore 产品化程度）

- 缓存：`ICacheManager`（内存 + 可选 Redis 二级）+ 模块卸载时按前缀失效。
- 审计：`SaveChanges` 拦截器自动记录实体变更（BB 已有基础）+ 请求级操作日志，后台可查询。
- 全文搜索为可选内核抽象（EF 全文索引起步，可接 ES Provider），后台数据检索用；不做面向公众的 SEO。

#### D6 认证授权（补齐短板，v1 必达）

- Cookie（BFF 场景）+ JWT（纯 API 场景）双通道；OpenAPI 暴露在 ApiHost。
- 权限 = manifest 声明点 → 首装种子入库 → 角色-权限分配 → 端点授权策略（`module.upload` 等管理权限仅内置角色）→ 前端菜单/按钮按权限渲染。

#### D7 首装与配置（取 BB）

- 423 引导门槛 + `/setup`：选数据库（连接测试）、Redis/SMTP/对象存储可选实连校验、管理员种子、模块自动加载。
- 密钥不入库：`appsettings.{Env}.local.json` / 环境变量（BB 惯例）。

### 4.4 分阶段实施路线

| 批次 | 内容 | 验收标准 |
|---|---|---|
| **B1 骨架** | 解决方案 + 中央包管理 + Abstractions/ModuleRuntime（移植 BB）+ Host.Api/Host.Web 可启动 | 空宿主跑通，模块 POC 装卸不重启 |
| **B2 数据与首装** | Persistence + 4 个 Data Provider + 首装向导 + Platform.Settings | 三库安装跑通，重启配置持久 |
| **B3 Identity** | 认证授权全套 + 用户/角色/菜单/权限管理页 | 登录、权限点生效、菜单过滤、用户/角色 CRUD |
| **B4 后台标准模块** | Platform.Auditing / Tasks / Files / Notifications / Dashboard | 各管理页可用，审计自动记录 |
| **B5 前端动态化** | Web RCL 动态路由 + 模块市场 UI + 本地化页 | 模块安装后页面/菜单即时出现 |
| **B6 工程收尾** | 主题引擎 v1 + 架构测试 + Docker 部署 | 全量构建 0 警告，架构测试通过，compose 一键起 |

### 4.5 风险与注意点（来自两项目的实战教训）

1. **ALC 类型身份分裂**是模块系统第一大坑——平台契约程序集必须进共享白名单回落默认 ALC（BB 源码注释原话）。
2. RCL 页面需在**两处**声明 `AddAdditionalAssemblies`，漏一处即路由 404（BB 批次 2 实测 gotcha）。
3. SQLite 不支持 `DateTimeOffset` 排序——主键用 Guid v7（时间有序）规避。
4. 全局 `DevBypass` 类开关必须显式 false，防止跳过首装流程。
5. 模块 ALC 内第三方包（如 AI SDK）走包内私有解析，不进白名单；宿主已引用的（如 EF Provider、UI 库）必须白名单。

---

*本文档基于对两个项目源码的实地走读（含模块运行时源码、manifest、ADR、ROADMAP）整理，可直接作为新框架的立项输入。*
