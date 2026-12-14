namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>
/// 外部模块通过字符串频道委托 Files 模块登记字节文件元数据的载荷。
/// Id 由发布方保持稳定，订阅方按 Id upsert；未安装 Files 模块时无人订阅，
/// 不产生任何数据库记录（字节仍由 IFileStore 保管，业务侧自行维护引用）。
/// </summary>
public sealed record ExternalFileRecord(
    Guid Id,
    string Name,
    string ContentType,
    long SizeBytes,
    string StorageKey,
    string StorageProvider,
    string SourceModule,
    string? OwnerUserId = null);

/// <summary>
/// 调用 <see cref="IFileStore.UploadAsync"/> 时可传入以指定登记身份；
/// 不传时由 Router 按默认规则生成（SourceModule=files、Id=Guid v7、Name=原始文件名），即默认登记。
/// </summary>
public sealed record ExternalFileDescriptor(
    Guid Id,
    string SourceModule,
    string Name,
    string? OwnerUserId = null);

/// <summary>外部文件登记频道约定：发布方与订阅方仅依赖频道名 + JSON 载荷。</summary>
public static class ExternalFileChannels
{
    public const string RegisterPrefix = "sf:files/register/";

    public static string Register(string sourceModule, Guid id) =>
        $"{RegisterPrefix}{sourceModule}/{id:N}";
}
