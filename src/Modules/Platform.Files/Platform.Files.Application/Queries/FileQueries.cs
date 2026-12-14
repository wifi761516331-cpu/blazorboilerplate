using Mapster;
using Microsoft.EntityFrameworkCore;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Files.Application;

/// <summary>文件元数据 OData 分页查询处理器。</summary>
public sealed class QueryFilesHandler(IFileDbContext db)
    : IQueryHandler<ODataQuery<StoredFileDto>, PagedResult<StoredFileDto>>
{
    public Task<PagedResult<StoredFileDto>> HandleAsync(ODataQuery<StoredFileDto> query, CancellationToken ct = default) =>
        db.Files.AsNoTracking()
            .OrderByDescending(f => f.CreatedAtUtc)
            .ProjectToType<StoredFileDto>()
            .ToODataPagedResultAsync(query.Options, ct: ct);
}

/// <summary>文件下载结果（包含只读流、MIME 类型、原始文件名、字节数与最后修改时间）。</summary>
public sealed record DownloadFileResult(Stream Stream, string ContentType, string FileName, long SizeBytes, DateTimeOffset ModifiedAtUtc);

/// <summary>按 Id 下载文件查询（元数据或物理内容缺失时返回 null）。</summary>
public sealed record DownloadFileQuery(Guid Id) : IQuery<DownloadFileResult?>;

public sealed class DownloadFileHandler(IFileDbContext db, IFileStore store)
    : IQueryHandler<DownloadFileQuery, DownloadFileResult?>
{
    public async Task<DownloadFileResult?> HandleAsync(DownloadFileQuery query, CancellationToken ct = default)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == query.Id, ct);
        if (file is null)
            return null;

        var stream = await store.DownloadAsync(AsRef(file), ct);
        return stream is null ? null : new DownloadFileResult(stream, file.ContentType, file.Name, file.SizeBytes,
            file.ModifiedAtUtc ?? file.CreatedAtUtc);
    }

    internal static FileRef AsRef(Domain.StoredFile file) =>
        new(file.StorageKey, file.StorageProvider, file.Name, file.ContentType, file.SizeBytes);
}

/// <summary>按存储键下载字节（通用 Blob 端点用，元数据缺失时返回 null）。</summary>
public sealed record DownloadBlobQuery(string Key) : IQuery<DownloadFileResult?>;

public sealed class DownloadBlobHandler(IFileDbContext db, IFileStore store)
    : IQueryHandler<DownloadBlobQuery, DownloadFileResult?>
{
    public async Task<DownloadFileResult?> HandleAsync(DownloadBlobQuery query, CancellationToken ct = default)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.StorageKey == query.Key, ct);
        if (file is null)
            return null;
        var stream = await store.DownloadAsync(DownloadFileHandler.AsRef(file), ct);
        return stream is null ? null : new DownloadFileResult(stream, file.ContentType, file.Name, file.SizeBytes,
            file.ModifiedAtUtc ?? file.CreatedAtUtc);
    }
}

/// <summary>文件模块运行时配置（供前端上传卡片实时读取上限）。</summary>
public sealed record FileConfigDto(int MaxUploadSizeMb);

/// <summary>查询文件模块当前热配置。</summary>
public sealed record GetFileConfigQuery : IQuery<FileConfigDto>;

public sealed class GetFileConfigHandler(ISettingsService settings)
    : IQueryHandler<GetFileConfigQuery, FileConfigDto>
{
    public Task<FileConfigDto> HandleAsync(GetFileConfigQuery query, CancellationToken ct = default) =>
        Task.FromResult(new FileConfigDto(settings.GetInt("files.maxUploadSizeMb", 50, 1, 500)));
}
