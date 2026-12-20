using System.Collections.Concurrent;
using BlazorBoilerplate.Abstractions.EventBus;

namespace Module.Demo.Application;

/// <summary>单条已消费的分布式文件上传事件记录（供演示与诊断查看跨 Pod 投递）。</summary>
public sealed record ReceivedFileUploadedRecord(
    Guid FileId,
    string FileName,
    string ContentType,
    string StorageKey,
    string Scene,
    string Url,
    string SourcePod,
    string ConsumerPod,
    DateTimeOffset UploadedAtUtc,
    DateTimeOffset ReceivedAtUtc);

/// <summary>Demo 模块内存环形记录器：保存最近 50 条通过 CAP/Redis 消费到的分布式事件。</summary>
public sealed class DistributedEventDemoStore
{
    private const int MaxItems = 50;
    private readonly ConcurrentQueue<ReceivedFileUploadedRecord> _records = new();

    public void Record(FileUploadedIntegrationEvent evt)
    {
        _records.Enqueue(new ReceivedFileUploadedRecord(
            evt.FileId,
            evt.FileName,
            evt.ContentType,
            evt.StorageKey,
            evt.Scene,
            evt.Url,
            evt.SourcePod,
            Environment.MachineName,
            evt.UploadedAtUtc,
            DateTimeOffset.UtcNow));

        while (_records.Count > MaxItems && _records.TryDequeue(out _)) { }
    }

    public IReadOnlyList<ReceivedFileUploadedRecord> Snapshot()
        => _records.Reverse().ToArray();
}
