namespace Platform.Files.Application;

/// <summary>文件 OData 查询投影 DTO。</summary>
public sealed class StoredFileDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>存储键（物理文件定位）。</summary>
    public string StorageKey { get; set; } = "";
    /// <summary>MIME 类型。</summary>
    public string ContentType { get; set; } = "";
    /// <summary>大小（字节）。</summary>
    public long SizeBytes { get; set; }
    /// <summary>存储提供者。</summary>
    public string StorageProvider { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}
