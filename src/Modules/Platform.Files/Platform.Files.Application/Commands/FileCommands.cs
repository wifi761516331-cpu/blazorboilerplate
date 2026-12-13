using Microsoft.EntityFrameworkCore;
using Platform.Files.Domain;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Files.Application;

/// <summary>上传文件命令：先校验热配置大小上限，再写物理内容与元数据（物理失败则不产生孤儿元数据）。</summary>
public sealed record UploadFileCommand(string Name, string ContentType, Stream Content) : ICommand<Guid>;

public sealed class UploadFileHandler(IFileDbContext db, IFileStore store, ISettingsService settings)
    : ICommandHandler<UploadFileCommand, Guid>
{
    public async Task<Guid> HandleAsync(UploadFileCommand command, CancellationToken ct = default)
    {
        var maxMb = settings.GetInt("files.maxUploadSizeMb", 50, 1, 500);
        var maxBytes = maxMb * 1024L * 1024L;
        // seekable 流可提前快速拒绝；不可 seek 流靠 SizeLimitedStream 在写入过程中真实计数兜底。
        if (command.Content.CanSeek && command.Content.Length > maxBytes)
            throw new DomainRuleException($"文件大小超过系统限制（最大 {maxMb} MB）。");

        // 先定 id → 派生 key，保证元数据 StorageKey 与物理 key 完全一致（补偿删除不会删错）。
        var id = Guid.CreateVersion7();
        var ext = Path.GetExtension(command.Name.Trim());
        var key = $"{id}{ext}".ToLowerInvariant();
        FileRef? fileRef = null;

        try
        {
            await using var limited = new SizeLimitedStream(command.Content, maxBytes, maxMb);
            fileRef = await store.SaveAsync(command.Name, command.ContentType, limited, key: key, ct: ct);

            var file = StoredFile.Create(command.Name, command.ContentType, fileRef.SizeBytes,
                storageProvider: fileRef.Provider, id: id);
            db.Files.Add(file);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // 写入超限 / 物理失败 / 元数据失败都要清理：SaveAsync 未返回时用已知 key 构造引用补偿，
            // 避免留下部分写入的孤儿字节。
            var cleanupRef = fileRef ?? new FileRef(key, store.DefaultProvider,
                command.Name, command.ContentType, 0);
            try { await store.DeleteAsync(cleanupRef, ct); }
            catch { /* 补偿失败不掩盖原始异常 */ }
            throw;
        }
        return id;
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
