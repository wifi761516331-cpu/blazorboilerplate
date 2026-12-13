using BlazorBoilerplate.Cqrs;

namespace Platform.Files.Domain;

/// <summary>文件模块权限点目录（模块自治声明，宿主 IPermissionCatalog 汇总生效）。</summary>
public static class FilesPermissions
{
    public static readonly (string Key, string Name)[] All =
    [
        ("Files.Read", "查看与下载文件"),
        ("Files.Upload", "上传文件"),
        ("Files.Delete", "删除文件"),
    ];
}

/// <summary>
/// 文件聚合：上传文件的元数据（物理内容由 IFileStorage 按存储键保管，聚合只描述"是什么"）。
/// 名称与存储键创建时确定；删除时元数据与物理文件一并清理。
/// </summary>
public sealed class StoredFile : ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public Guid Id { get; private set; }
    /// <summary>原始文件名（展示用）。</summary>
    public string Name { get; private set; } = "";
    /// <summary>存储键（物理文件定位：默认 {Id}{扩展名}）。</summary>
    public string StorageKey { get; private set; } = "";
    /// <summary>MIME 类型。</summary>
    public string ContentType { get; private set; } = "application/octet-stream";
    /// <summary>文件大小（字节）。</summary>
    public long SizeBytes { get; private set; }
    /// <summary>存储提供者标识（local / s3 …，当前实现 local）。</summary>
    public string StorageProvider { get; private set; } = "local";
    /// <summary>上传时间（UTC，SQLite 排序兼容）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间（审计侦听器写入）。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人（审计侦听器写入）。</summary>
    public string? DeletedBy { get; private set; }


    private StoredFile() { }

    public static StoredFile Create(string name, string contentType, long sizeBytes,
        string storageProvider = "local", Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("文件名不能为空。");
        if (sizeBytes <= 0)
            throw new DomainRuleException("文件内容不能为空。");

        id ??= Guid.CreateVersion7();
        var ext = Path.GetExtension(name.Trim());
        return new StoredFile
        {
            Id = id.Value,
            Name = name.Trim(),
            StorageKey = $"{id.Value}{ext}".ToLowerInvariant(),
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim(),
            SizeBytes = sizeBytes,
            StorageProvider = string.IsNullOrWhiteSpace(storageProvider) ? "local" : storageProvider.Trim(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }
}
