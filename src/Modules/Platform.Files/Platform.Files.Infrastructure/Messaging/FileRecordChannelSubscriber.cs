using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;
using Platform.Files.Domain;

namespace Platform.Files.Infrastructure;

/// <summary>
/// 外部文件登记订阅器：订阅 <c>sf:files/register/</c>，把其他模块（如头像）委托的字节文件
/// 写入本模块 files.db 的 StoredFile 元数据。未安装本模块时没有订阅者，发布方不会落库。
/// </summary>
public sealed class FileRecordChannelSubscriber(
    IChannelBus bus,
    Func<FileDbContext> dbFactory,
    ILogger<FileRecordChannelSubscriber> logger) : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private IChannelSubscription? _subscription;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = await bus.SubscribeAsync(
            ExternalFileChannels.RegisterPrefix,
            (_, message) => HandleAsync(message),
            moduleId: "files",
            cancellationToken);
    }

    private async Task HandleAsync(string message)
    {
        ExternalFileRecord? record;
        try
        {
            record = JsonSerializer.Deserialize<ExternalFileRecord>(message, JsonOptions);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "外部文件登记载荷解析失败，已忽略");
            return;
        }

        if (record is null || string.IsNullOrWhiteSpace(record.StorageKey))
            return;

        // 基础设施内部保留来源（如集群模块包）不登记为用户可见文件
        if (ExternalFileSources.IsInternal(record.SourceModule))
            return;

        try
        {
            await using var db = dbFactory();
            // 忽略软删除过滤：文件管理里删掉过的头像重新上传时直接恢复记录。
            var existing = await db.Files.IgnoreQueryFilters()
                .FirstOrDefaultAsync(f => f.Id == record.Id);

            if (existing is null)
            {
                db.Files.Add(StoredFile.CreateExternal(
                    record.Id, record.Name, record.ContentType, record.SizeBytes,
                    record.StorageKey, record.StorageProvider));
            }
            else
            {
                existing.UpdateExternal(
                    record.Name, record.ContentType, record.SizeBytes,
                    record.StorageKey, record.StorageProvider);
            }

            await db.SaveChangesAsync();
            logger.LogInformation("已登记外部文件：{Name}（{SourceModule}）", record.Name, record.SourceModule);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 系统未安装等场景：files.db 不可用，总线保留消息，首装完成后可重放。
            logger.LogError(ex, "外部文件登记失败：{Key}", record.StorageKey);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // 必须退订：订阅闭包持有本模块对象，不退订会钉住可回收 ALC。
        if (_subscription is not null)
            await _subscription.DisposeAsync();
    }
}
