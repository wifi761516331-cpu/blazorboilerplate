namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>
/// 文件引用：任何模块拿到它即可存取字节，不依赖 Files 模块。
/// </summary>
/// <param name="Key">存储键（{guid}{ext}，provider 内唯一）。</param>
/// <param name="Provider">存储提供者标识：local / s3。</param>
/// <param name="FileName">原始文件名（展示用）。</param>
/// <param name="ContentType">MIME 类型。</param>
/// <param name="SizeBytes">字节数。</param>
/// <param name="Url">可选访问地址（local=端点 URL；s3=预签名 URL）。</param>
public sealed record FileRef(
    string Key,
    string Provider,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Url = null);
