namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>
/// 平台文件存储契约：字节流的存/取/删，provider 无关。
/// 由宿主注册单例并经 BridgeHostServices 桥接给各模块，任何模块可直接注入使用。
/// </summary>
public interface IFileStore
{
    /// <summary>配置决定的默认 provider（local / s3）。</summary>
    string DefaultProvider { get; }

    /// <summary>
    /// 写字节并返回引用（不写任何业务元数据，由调用方决定如何记账）。
    /// </summary>
    /// <param name="fileName">原始文件名（取扩展名用）。</param>
    /// <param name="contentType">MIME 类型。</param>
    /// <param name="content">字节流。</param>
    /// <param name="key">可选存储键；传入时必须与返回值 Key 一致（供元数据提前生成 Id 的场景）。</param>
    /// <param name="provider">可选 provider；空则用 DefaultProvider。</param>
    Task<FileRef> SaveAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null, CancellationToken ct = default);

    /// <summary>打开字节流（调用方负责释放）；不存在返回 null。</summary>
    Task<Stream?> OpenAsync(FileRef file, CancellationToken ct = default);

    /// <summary>删除物理字节；不存在不抛异常。</summary>
    Task DeleteAsync(FileRef file, CancellationToken ct = default);

    /// <summary>是否存在。</summary>
    Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default);

    /// <summary>
    /// 可公开访问地址：local 返回 /api/files/blob/{key}，s3 返回预签名 URL；null 表示不支持。
    /// </summary>
    string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null);
}
