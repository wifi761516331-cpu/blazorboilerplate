# 文件存储能力平台化 · 实施任务书

> 目标：把"文件上传/下载"从 `Platform.Files` 模块的私有能力，下沉为框架层平台能力（`IFileStore`），
> 支持本地磁盘与 S3（含 MinIO/R2）两种 provider 按配置切换。`Platform.Files` 瘦身为"元数据账本 + 管理界面"。
>
> 决策前提（已确认）：
> 1. S3 客户端用 **AWSSDK.S3**（宿主框架层依赖，模块不直接引用）。
> 2. 文件**元数据留在 Files 模块**（files.db 的 StoredFile 聚合），只把字节流读写下沉。
> 3. 本次交付 = 本任务书；确认后再进入编码实施。

---

## 1. 架构总览

### 1.1 三层职责

| 层 | 程序集 | 职责 |
|---|---|---|
| 契约 | `BlazorBoilerplate.Abstractions.FileStorage` | `IFileStore`、`FileRef`、`FileStorageOptions`；**必须在 ALC 白名单程序集**，保证类型身份单一 |
| 实现 | `BlazorBoilerplate.FileStorage`（新建，框架层独立项目） | `LocalFileStore`、`S3FileStore`、`FileStoreRouter`；宿主静态引用 |
| 管理 | `Platform.Files`（现有模块，瘦身） | `StoredFile` 元数据账本 + 管理 UI + OData 查询 + 权限；字节读写委托 `IFileStore` |

### 1.2 依赖方向（严禁反向）

```
Host.Api ──静态引用──> BlazorBoilerplate.FileStorage ──> Abstractions
   │                          │
   │ AddSmartModules()        │ AddSmartFileStorage(config)
   ▼                          ▼
ModuleRuntime ──BridgeHostServices──> 模块容器（IFileStore 单例注入）
                                        │
                                        ▼
                              Platform.Files（只依赖 Abstractions 契约）

模块目录禁止出现：BlazorBoilerplate.Abstractions.dll / BlazorBoilerplate.FileStorage.dll / AWSSDK.*.dll
（白名单契约 + 宿主框架层依赖，均由根 provider 桥接，模块只认契约类型）
```

### 1.3 关键不变量

- **类型身份单一**：`IFileStore`/`FileRef` 定义在 `BlazorBoilerplate.Abstractions`，已在
  `ModuleLoadContext.SharedAssemblies` 白名单内，模块与宿主拿到同一类型，桥接成立。
- **根 provider 桥接**：遵循 2026-12-12 修复结论，宿主 `AddSmartModules` 注册 `IFileStore` 单例，
  `BridgeHostServices` 桥接给模块；绝不把 HTTP 请求 Scope 的 provider 传进去。
- **provider 无关**：上层只见 `FileRef`，不感知 local/s3；切换配置不影响已存文件。
- **命名遵循架构守卫**：守卫正则 `\bclass\s+\w+(Record|Store)\b` 禁止 `*Store` 类名，故实现类命名 `LocalFileProvider`/`S3FileProvider`（契约接口 `IFileStore` 是 interface 不受限）。
- **provider 懒加载**：`FileStoreRouter` 接收 `provider → Func<IFileStore>` 工厂字典，按需构造。默认 local 时**绝不实例化 S3FileProvider**，避免 AWS 默认凭据链在启动时探测 IMDS（169.254.169.254），否则真实部署启动被拖慢/在受限网络报错。

---

## 2. 契约层（BlazorBoilerplate.Abstractions）

### 2.1 新增目录与文件

路径：`src/Framework/BlazorBoilerplate.Abstractions/FileStorage/`

**`FileRef.cs`**

```csharp
namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>文件引用：任何模块拿到它即可存取字节，不依赖 Files 模块。</summary>
/// <param name="Key">存储键（{guid}{ext}，provider 内唯一）</param>
/// <param name="Provider">存储提供者标识：local / s3</param>
/// <param name="FileName">原始文件名（展示用）</param>
/// <param name="ContentType">MIME</param>
/// <param name="SizeBytes">字节数</param>
/// <param name="Url">可选访问地址（local=端点 URL；s3=预签名 URL）</param>
public sealed record FileRef(
    string Key, string Provider, string FileName, string ContentType,
    long SizeBytes, string? Url = null);
```

**`IFileStore.cs`**

```csharp
namespace BlazorBoilerplate.Abstractions.FileStorage;

public interface IFileStore
{
    string DefaultProvider { get; }

    /// <summary>生成 key、写字节、返回引用（不写任何元数据，由调用方决定）。</summary>
    Task<FileRef> UploadAsync(string fileName, string contentType, Stream content,
        string? provider = null, CancellationToken ct = default);

    Task<Stream?> DownloadAsync(FileRef file, CancellationToken ct = default);
    Task DeleteAsync(FileRef file, CancellationToken ct = default);
    Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default);

    /// <summary>可公开访问地址；local 返回 /api/files/blob/{key}，s3 返回预签名 URL，null=不支持。</summary>
    string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null);
}
```

**`FileStorageOptions.cs`**

```csharp
namespace BlazorBoilerplate.Abstractions.FileStorage;

public sealed class FileStorageOptions
{
    public const string SectionName = "BlazorBoilerplate:FileStorage";
    public string Default { get; set; } = "local";
    public LocalOptions Local { get; set; } = new();
    public S3Options S3 { get; set; } = new();

    public sealed class LocalOptions
    {
        public string RootPath { get; set; } = "files"; // 相对 DataDirectory
    }

    public sealed class S3Options
    {
        public string ServiceUrl { get; set; } = "";     // 空=AWS；填=MinIO/R2
        public string Bucket { get; set; } = "";
        public string Region { get; set; } = "us-east-1";
        public string AccessKey { get; set; } = "";
        public string SecretKey { get; set; } = "";
        public bool ForcePathStyle { get; set; }         // MinIO 必须 true
    }
}
```

> 注意：契约项目现有命名空间为 `BlazorBoilerplate.Abstractions.Caching` 等同级结构，保持同风格。
> `FileStorageOptions` 若不愿放契约层，可移到实现层并在契约层只留 provider 常量；本任务书按放契约层处理，便于宿主从配置绑定。

---

## 3. 实现层（新建 BlazorBoilerplate.FileStorage）

### 3.1 项目骨架

路径：`src/Framework/BlazorBoilerplate.FileStorage/`

`BlazorBoilerplate.FileStorage.csproj`：
- `TargetFramework net10.0`，`Nullable enable`，`ImplicitUsings enable`。
- 项目引用：`BlazorBoilerplate.Abstractions`。
- NuGet：`AWSSDK.S3` **固定版本 `3.7.412.1`**（本机 nuget 缓存已有 3.7.400/3.7.412.1/4.0.x，选 3.7.x 稳定线；离线可 restore）。
- 不引用 Cqrs/Persistence/任何业务模块。

### 3.2 文件清单

| 文件 | 说明 |
|---|---|
| `LocalFileStore.cs` | 从 `Platform.Files.Infrastructure/FileStorage.cs` 整体搬迁 `LocalFileStorage` 逻辑（含 `ResolveSafePath` 防穿越、懒建目录），实现 `IFileStore`；`UploadAsync` 内生成 key（`Guid.CreateVersion7()` + 小写扩展名），写成功返回 `FileRef`；`GetPublicUrl` 返回 `/api/files/blob/{key}` |
| `S3FileStore.cs` | AWSSDK.S3：`AmazonS3Client` 按 options 构造（`ServiceURL`/`ForcePathStyle`/`Region`/凭据）；`UploadAsync` 用 `PutObjectAsync`（带 ContentType）；`DownloadAsync` 用 `GetObjectAsync` 返回 `ResponseStream`；`DeleteAsync`=`DeleteObjectAsync`；`ExistsAsync`=`GetObjectMetadataAsync` 捕获 404；`GetPublicUrl` 用 `GetPresignedURLRequest`（默认 1 小时，可传 expiresIn） |
| `FileStoreRouter.cs` | 组合所有 provider（字典 `provider->IFileStore`），实现 `IFileStore`：`UploadAsync` 取 `provider ?? DefaultProvider` 分发；`Open/Delete/Exists` 一律按 `file.Provider` 分发（**保证老文件按原 provider 读**）；`GetPublicUrl` 同理 |
| `FileStorageServiceCollectionExtensions.cs` | `AddSmartFileStorage(this IServiceCollection, IConfiguration)`：`Bind(FileStorageOptions.SectionName)` → 注册 `LocalFileStore`、`S3FileStore`（单例）→ `TryAddSingleton<IFileStore, FileStoreRouter>` |
| `S3FileStore.cs` 凭据处理 | AccessKey/SecretKey 允许为空 → 走 AWS 默认凭据链（环境变量/实例角色）；配置项仅作为显式覆盖 |

### 3.3 S3 key 与兼容细节

- key = `{Guid.CreateVersion7():N}{ext.ToLowerInvariant()}`，扁平存放，避免前缀热点。
- MinIO/R2：`ServiceUrl` 非空且 `ForcePathStyle=true`；AWS 标准：留空 + `ForcePathStyle=false`。
- 凭据安全：appsettings 里留空，生产用环境变量 `BlazorBoilerplate__FileStorage__S3__AccessKey` 注入；不要把密钥写进仓库。
- `DownloadAsync` 返回的 `ResponseStream` 由调用方释放；`DownloadFileHandler` 用 `File(result.Stream, ...)` 时流生命周期交给 ASP.NET。

---

## 4. 宿主接线（BlazorBoilerplate.Host.Api）

### 4.1 注册

`src/Hosts/BlazorBoilerplate.Host.Api/Program.cs`，在 `AddSmartModules(...)` 之前或之后加一行：

```csharp
services.AddSmartFileStorage(builder.Configuration); // IFileStore 单例，供模块桥接
```

> 只需 API 宿主注册（只有它调 `AddSmartModules` 并承载模块控制器）；Web 宿主是 BFF 代理，不直接存字节。

### 4.2 桥接

`src/Framework/BlazorBoilerplate.ModuleRuntime/Lifecycle/ModuleRuntimeHost.cs` 的 `BridgeHostServices` 内加：

```csharp
if (hostProvider.GetService(typeof(BlazorBoilerplate.Abstractions.FileStorage.IFileStore)) is
    BlazorBoilerplate.Abstractions.FileStorage.IFileStore fileStore)
    moduleServices.AddSingleton(fileStore);
```

> 显式标注类型（`is { } x` 会推断成 object，服务键错）。注意 `BlazorBoilerplate.FileStorage.dll` 与 `AWSSDK.*.dll` **不进模块目录**，模块容器解析 `IFileStore` 走桥接单例。

### 4.3 解决方案挂接

`BlazorBoilerplate.sln` 增加 `BlazorBoilerplate.FileStorage` 项目条目（GUID 按现有 `{A1000001-...}` 规整占位风格分配）。
**警告**：`dotnet sln add` 会建冗余同名 solution folder（MSB5004/MSB5023），加完必须检查 `NestedProjects` 有无孤儿引用、folder 有无重名。

---

## 5. Files 模块瘦身

### 5.1 删除

- `src/Modules/Platform.Files/Platform.Files.Application/IFileStorage.cs`
- `src/Modules/Platform.Files/Platform.Files.Infrastructure/FileStorage.cs`（`LocalFileStorage` 已上移框架层）

### 5.2 改造 Application 层

**`Platform.Files.Application.csproj`**：新增 `ProjectReference` 到 `BlazorBoilerplate.Abstractions`（若尚未直接引用）。
**移除**对已删 `IFileStorage` 的引用，改用 `BlazorBoilerplate.Abstractions.FileStorage.IFileStore`。

**`FileCommands.cs`**：
- `UploadFileHandler`：注入 `IFileStore`（替换 `IFileStorage`）。
  - 大小上限校验逻辑保留（`files.maxUploadSizeMb`）。
  - 调用 `var fileRef = await store.UploadAsync(command.Name, command.ContentType, command.Content, ct: ct)`。
  - `StoredFile.Create(...)` 增加/改用 `fileRef.Provider` 写入 `StorageProvider`（当前签名已有 `storageProvider` 参数，直接传）。
  - 元数据 `StorageKey` 与 `fileRef.Key` 保持一致（现聚合内 `StorageKey = {Id}{ext}`，需让 `UploadAsync` 接受指定 key 或让聚合以 `fileRef.Key` 重建——见 5.4）。
  - 补偿逻辑保留：物理失败不写元数据；写元数据失败则 `store.DeleteAsync(fileRef, ct)` 回滚字节。
- `DeleteFileHandler`：注入 `IFileStore`；从元数据构造 `FileRef`（用 `StorageKey`/`StorageProvider`/`Name`/`ContentType`/`SizeBytes`）→ `store.DeleteAsync`。先删元数据再删字节的既有顺序保留。

**`FileQueries.cs`**：
- `DownloadFileHandler`：注入 `IFileStore`；查元数据 → 构造 `FileRef` → `store.DownloadAsync`；流为空返回 null。
- `StoredFileDto` 可新增 `Provider`、`Url`（由 `store.GetPublicUrl` 计算或前端拼）；不改 OData 投影约定（Mapster `ProjectToType`，Url 若有则单独赋值）。

### 5.3 新增通用字节端点（宿主级）

在 `Platform.Files/Controllers/FilesController.cs` 增加（仍走 `MapControllerRoute` 约定路由、`RequirePermission("Files.Read")`）：

```csharp
[HttpGet]
public async Task<IActionResult> Blob(string key, CancellationToken ct)
// 查元数据 → 构造 FileRef → IFileStore.DownloadAsync → File(stream, contentType, fileName)
```

> 这是给 `GetPublicUrl` / 其他模块引用的稳定下载 URL。其他模块若只需字节、不需元数据，可直接注入桥接的 `IFileStore` 自取流，无需经过 Files 模块——这正是"能力独立"的体现。

### 5.4 聚合与 key 一致性（重要）

现状：`StoredFile.Create` 内部生成 `StorageKey = {Id}{ext}`，而 `IFileStore.UploadAsync` 也会生成 key。二者必须统一，避免补偿删错文件。二选一：

- **方案 A（推荐）**：`IFileStore.UploadAsync` 增加可选 `key` 参数；上传时先用 `Guid.CreateVersion7()` 生成 id → 派生 key → 传给 `UploadAsync` 与 `StoredFile.Create(id: id)`，保证元数据 key = 物理 key。
- **方案 B**：`UploadAsync` 返回 `FileRef.Key`，`StoredFile.Create` 增加 `storageKey` 参数以重建指定 key（需新增重载）。

任务书按 A 写；`IFileStore` 签名相应增加 `string? key = null` 参数。

### 5.5 注册移除

`PlatformFilesModule.cs`：删除本地磁盘存储注册块（原 `services.AddSingleton<Application.IFileStorage>(...)`），`IFileStore` 由宿主桥接注入。

### 5.6 部署脚本

`scripts/deploy_modules.py`：确认不再需要拷贝 `IFileStorage.cs`/`FileStorage.cs`（它们本就不产出独立 dll，逻辑并入 `Platform.Files.Infrastructure.dll`，无需改脚本）；但需确认 `modules/installed/files/1.0.0/` 下**不出现** `AWSSDK.*.dll` / `BlazorBoilerplate.FileStorage.dll`（它们属宿主，不随模块部署）。若发现误拷，从脚本拷贝清单排除。

---

## 6. 配置

`src/Hosts/BlazorBoilerplate.Host.Api/appsettings*.json`：

```json
"BlazorBoilerplate": {
  "FileStorage": {
    "Default": "local",
    "Local": { "RootPath": "files" },
    "S3": {
      "ServiceUrl": "",
      "Bucket": "",
      "Region": "us-east-1",
      "AccessKey": "",
      "SecretKey": "",
      "ForcePathStyle": false
    }
  }
}
```

- 默认 `local` → 行为与现在完全一致（零回归）。
- 切 S3：改 `Default: "s3"` + 填 `S3` 节；新文件写 S3，`FileRef.Provider=s3` 落元数据。
- 老文件 `StorageProvider=local` → `Open/Delete` 按 `file.Provider` 分发，仍从磁盘读，**平滑迁移**。

---

## 7. 测试

| 测试 | 位置 | 覆盖点 |
|---|---|---|
| Router 分发 | 新建 `tests/BlazorBoilerplate.FileStorage.Tests` | `Save(local/s3 指定)`、`Open/Delete` 按 FileRef.Provider 路由；Default 回退 |
| Local 读写 | 同上 | 保存→打开→删除→存在性；路径穿越 key 抛异常 |
| 路由分发（Stub provider） | 同上 | 默认/指定 provider 分发、按 FileRef.Provider 路由、默认 provider 未注册抛异常 |
| S3 路由（mock/MinIO） | 同上（待补） | 用 AWSSDK 接口 mock 或本地 MinIO；Put/Get/Delete/预签名 URL |
| Files 模块回归 | 端到端 curl | 上传→列表→下载→Blob 下载→删除全链路（默认 local）；元数据 StorageProvider=local 正确落库 |

实施结果：`tests/BlazorBoilerplate.FileStorage.Tests` 新增 10 用例全绿（Local 4 + Router 6）；S3 真实客户端用例待接 MinIO 后补。全量 **96/96**（Cqrs 70 + Rbac 16 + FileStorage 10），现有 86 用例无回退。

---

## 8. 实施顺序（确认任务书后执行）

1. 新建 `BlazorBoilerplate.FileStorage` 项目 + 入 sln（检查 NestedProjects）。
2. Abstractions 加 `FileStorage/` 三文件（契约变更 → 清理模块目录里的 `BlazorBoilerplate.Abstractions.dll` 私有副本）。
3. 实现 `LocalFileStore`/`S3FileStore`/`FileStoreRouter`/注册扩展。
4. 宿主 `Program.cs` 注册 + `BridgeHostServices` 桥接。
5. Files 模块瘦身（删两文件、改 3 个 handler、加 Blob 端点、改模块注册）。
6. `appsettings` 加配置节。
7. 编译全量（0 错误）→ 单元测试 → `python scripts/deploy_modules.py` 重部署 → 端到端验证（登录/上传/下载/删除/local↔s3 切换 + 老文件可读）。

## 9. 验收标准

- [ ] 默认 local 配置下，文件上传/下载/删除行为与改造前一致（零回归）。
- [ ] 切到 S3 配置后，新文件写入 Bucket，`GetPublicUrl` 返回预签名 URL，下载/删除正常。
- [ ] 历史 `local` 文件在切换到 S3 默认 provider 后仍可从磁盘读取删除。
- [ ] 任意模块可通过注入 `IFileStore` 直接存字节，无需引用 Files 模块。
- [ ] 模块目录无 `Abstractions/FileStorage/AWSSDK` 私有 dll；热装卸后 `IFileStore` 桥接不产生 `ObjectDisposedException`。
- [ ] 全量测试通过，编译 0 错误。
