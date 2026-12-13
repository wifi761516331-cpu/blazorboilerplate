using System.Text.Json.Serialization;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 模块清单（manifest.json）。声明式描述一个模块：身份、入口、依赖、权限点、前端资源。
/// 字段设计与 blazorboilerplate manifest 对齐，便于后续无缝迁移。
/// </summary>
public sealed class ModuleManifest
{
    /// <summary>模块唯一标识（小写，如 "hello"）。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>系统名（默认同 Id）。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>显示名。</summary>
    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    /// <summary>发布者 / 作者。</summary>
    [JsonPropertyName("publisher")]
    public string Publisher { get; set; } = "";

    /// <summary>模块简介。</summary>
    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    /// <summary>入口程序集文件名（如 "Sample.Hello.dll"）。</summary>
    [JsonPropertyName("entryAssembly")]
    public string EntryAssembly { get; set; } = "";

    /// <summary>入口类型全名，须实现 <see cref="IModule"/>。</summary>
    [JsonPropertyName("entryType")]
    public string EntryType { get; set; } = "";

    /// <summary>平台契约版本，宿主不匹配则拒绝加载。</summary>
    [JsonPropertyName("contractVersion")]
    public string ContractVersion { get; set; } = "1.0";

    /// <summary>依赖的其他模块 Id。</summary>
    [JsonPropertyName("dependencies")]
    public string[] Dependencies { get; set; } = [];

    /// <summary>显示顺序（同层加载排序）。</summary>
    [JsonPropertyName("displayOrder")]
    public int DisplayOrder { get; set; }

    /// <summary>必要模块：不可卸载（B1 仅标记，强制逻辑 B3 生效）。</summary>
    [JsonPropertyName("isEssential")]
    public bool IsEssential { get; set; }

    /// <summary>声明式权限点（键 + 显示名；权限矩阵分组按模块显示名聚合）。</summary>
    [JsonPropertyName("permissions")]
    public ManifestPermission[] Permissions { get; set; } = [];

    /// <summary>
    /// 声明式后台菜单项（BB/nop 式"模块自有契约"：菜单是模块自己的数据，写进自己的 manifest）。
    /// 各模块经自治 ModuleMenuAnnouncer 把此节发布到 sf:menus/upsert/{moduleId} 频道，
    /// Menus 模块订阅后自动同步进 admin-sidebar 系统菜单——模块接入侧边栏零代码，宿主不感知菜单。
    /// </summary>
    [JsonPropertyName("menu")]
    public ManifestMenuItem[] Menu { get; set; } = [];

    /// <summary>前端 RCL 程序集名（模块自带管理页面，B4 动态路由发现）。</summary>
    [JsonPropertyName("frontendAssembly")]
    public string? FrontendAssembly { get; set; }

    /// <summary>声明式模块配置项（Smartstore Setting 范式）：写入平台统一 Settings 存储，模块中心自动生成配置表单。</summary>
    [JsonPropertyName("settings")]
    public ManifestSetting[] Settings { get; set; } = [];

    [JsonIgnore]
    public string SystemName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

/// <summary>manifest 模块配置项声明（支持 string / int / bool / secret / select 控件自动渲染）。</summary>
public sealed class ManifestSetting
{
    /// <summary>全局唯一配置键（建议 "{moduleId}.{name}"，如 "tasks.scanIntervalSeconds"）。</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    /// <summary>展示名称（如 "调度扫描间隔（秒）"）。</summary>
    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    /// <summary>配置项说明提示。</summary>
    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    /// <summary>控件类型：string（默认）/ int / bool / secret / select。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "string";

    /// <summary>默认值（未保存过时使用）。</summary>
    [JsonPropertyName("defaultValue")]
    public string DefaultValue { get; set; } = "";

    /// <summary>type="select" 时的可选值列表。</summary>
    [JsonPropertyName("options")]
    public string[] Options { get; set; } = [];

    /// <summary>可选配置分组名。</summary>
    [JsonPropertyName("group")]
    public string Group { get; set; } = "";
}

/// <summary>manifest 菜单节的单条后台菜单项声明。</summary>
public sealed class ManifestMenuItem
{
    /// <summary>项级稳定标识（同步 upsert 锚点，建议 "{moduleId}/{key}"，如 "identity/users"）。</summary>
    [JsonPropertyName("systemName")]
    public string SystemName { get; set; } = "";

    /// <summary>显示标题（如 "用户管理"）。</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    /// <summary>应用内路由（以 / 开头，如 "/users"）。</summary>
    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    /// <summary>图标语义名（对齐宿主 Icon 组件映射，如 "users"；可空）。</summary>
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    /// <summary>可见所需权限码（空 = 登录即可见；渲染端按用户权限过滤）。</summary>
    [JsonPropertyName("permission")]
    public string Permission { get; set; } = "";

    /// <summary>分组标题（如 "用户与权限"；同组项挂同一分组头下，可空 = 根级）。</summary>
    [JsonPropertyName("group")]
    public string Group { get; set; } = "";

    /// <summary>组内排序（小在前）。</summary>
    [JsonPropertyName("displayOrder")]
    public int DisplayOrder { get; set; }
}

/// <summary>manifest 权限节的单条权限点声明（键 + 中文显示名）。</summary>
public sealed class ManifestPermission
{
    /// <summary>权限码（{模块}.{资源}.{动作}，与 RequirePermission 特性一致，如 "Identity.Users.Read"）。</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    /// <summary>权限矩阵展示名（如 "查看用户"）。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
}

/// <summary>平台契约版本，模块 contractVersion 必须落在此区间内。</summary>
public static class PlatformContract
{
    public const string CurrentVersion = "1.0";
}
