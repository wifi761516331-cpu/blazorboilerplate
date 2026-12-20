using Microsoft.EntityFrameworkCore;
using Platform.Files.Domain;
using BlazorBoilerplate.Abstractions.EventBus;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Files.Application;

/// <summary>上传结果：包含文件记录 Id、存储键与访问 URL。</summary>
public sealed record UploadedFileResult(Guid Id, string Key, string Url);

/// <summary>上传文件命令：先校验热配置大小上限，再写物理内容；元数据由登记事件写入（物理失败则不产生孤儿元数据）。</summary>
public sealed record UploadFileCommand(string Name, string ContentType, Stream Content, string? Scene = null) : ICommand<UploadedFileResult>;

public sealed class UploadFileHandler(
    IFileStore store,
    ISettingsService settings,
    IDistributedEventBus? eventBus = null)
    : ICommandHandler<UploadFileCommand, UploadedFileResult>
{
    public async Task<UploadedFileResult> HandleAsync(UploadFileCommand command, CancellationToken ct = default)
    {
        var maxMb = await settings.GetIntAsync("files.maxUploadSizeMb", 50, 1, 500, ct);
        var maxBytes = maxMb * 1024L * 1024L;
        // seekable 流可提前快速拒绝；不可 seek 流靠 SizeLimitedStream 在写入过程中真实计数兜底。
        if (command.Content.CanSeek && command.Content.Length > maxBytes)
            throw new DomainRuleException($"文件大小超过系统限制（最大 {maxMb} MB）。");

        var scene = string.IsNullOrWhiteSpace(command.Scene) ? "files" : command.Scene.Trim().ToLowerInvariant();

        // 先定 id → 派生 key，并作为登记 Id 传给事件订阅器，保证返回的 id 与元数据 Id 一致。
        var id = Guid.CreateVersion7();
        var ext = Path.GetExtension(command.Name.Trim());
        var key = $"{id}{ext}".ToLowerInvariant();
        FileRef? fileRef = null;

        try
        {
            await using var limited = new SizeLimitedStream(command.Content, maxBytes, maxMb);
            fileRef = await store.UploadAsync(command.Name, command.ContentType, limited,
                key: key,
                externalFile: new ExternalFileDescriptor(id, scene, command.Name),
                ct: ct);
        }
        catch
        {
            // 写入超限 / 物理失败都要清理：UploadAsync 未返回时用已知 key 构造引用补偿，
            // 避免留下部分写入的孤儿字节。
            var cleanupRef = fileRef ?? new FileRef(key, store.DefaultProvider,
                command.Name, command.ContentType, 0);
            try { await store.DeleteAsync(cleanupRef, ct); }
            catch { /* 补偿失败不掩盖原始异常 */ }
            throw;
        }
        var url = $"/api/file/{scene}/{fileRef.Key}";
        if (eventBus is not null)
        {
            await eventBus.PublishAsync(
                DistributedEventTopics.FileUploaded,
                new FileUploadedIntegrationEvent(
                    id, command.Name, command.ContentType, fileRef.Key, scene, url,
                    Environment.MachineName, DateTimeOffset.UtcNow),
                ct);
        }
        return new UploadedFileResult(id, fileRef.Key, url);
    }
}

/// <summary>删除文件命令：先删元数据，再删物理内容（物理残留可接受，元数据悬挂不可接受）。</summary>
public sealed record DeleteFileCommand(Guid Id) : ICommand<bool>;

public sealed class DeleteFileHandler(IFileDbContext db, IFileStore store)
    : ICommandHandler<DeleteFileCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteFileCommand command, CancellationToken ct = default)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (file is null)
            throw new DomainRuleException("文件不存在或已被删除。");
        await db.Files.Where(f => f.Id == command.Id).ExecuteDeleteAsync(ct);
        await store.DeleteAsync(DownloadFileHandler.AsRef(file), ct);
        return true;
    }
}
