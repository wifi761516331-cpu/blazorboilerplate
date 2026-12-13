using BlazorBoilerplate.Cqrs;
namespace BlazorBoilerplate.Persistence;

/// <summary>数据库 Provider 标识。</summary>
public static class DbProviders
{
    public const string PostgreSql = "postgresql";
    public const string MySql = "mysql";
    public const string SqlServer = "sqlserver";
    public const string Sqlite = "sqlite";

    public static readonly string[] All = [PostgreSql, MySql, SqlServer, Sqlite];

    public static bool IsValid(string provider) =>
        All.Contains(provider, StringComparer.OrdinalIgnoreCase);
}

/// <summary>平台通用键值设置实体（值以 JSON 序列化存储，支持任意强类型）。</summary>
public sealed class PlatformSetting : IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; set; }

    /// <summary>设置键（约定 "Group.Key"，如 "Platform.AdminEmail"）。</summary>
    public string Key { get; set; } = "";

    /// <summary>JSON 序列化的值。</summary>
    public string Value { get; set; } = "";

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

