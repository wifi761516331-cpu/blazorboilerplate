using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.FileStorage;
using Xunit;

namespace BlazorBoilerplate.FileStorage.Tests;

/// <summary>不可 seek 的只读流（模拟网络流/分片流），CanSeek=false 且 Length 不可用。</summary>
internal sealed class NonSeekableStream(byte[] data) : Stream
{
    private int _pos;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count)
    {
        var n = Math.Min(count, data.Length - _pos);
        if (n <= 0) return 0;
        Array.Copy(data, _pos, buffer, offset, n);
        _pos += n;
        return n;
    }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

public class FileStorageBugTests
{
    private static string NewTempDir() =>
        Path.Combine(Path.GetTempPath(), "sf-fs-bug-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// BUG B 复现：不可 seek 流上传时 SizeBytes 必须等于实际字节数。
    /// 当前实现 `content.CanSeek ? content.Length : 0` 会返回 0，
    /// 导致上层 StoredFile.Create 抛"文件内容不能为空"。
    /// </summary>
    [Fact]
    public async Task Save_NonSeekableStream_ReportsActualSize()
    {
        var dir = NewTempDir();
        try
        {
            var store = new LocalFileProvider(dir, "files");
            var bytes = new byte[] { 1, 2, 3, 4, 5, 6, 7 };
            await using var input = new NonSeekableStream(bytes);

            var file = await store.UploadAsync("data.bin", "application/octet-stream", input);

            Assert.Equal(bytes.Length, file.SizeBytes);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// BUG A 验证：Router 是单例，并发首次 Resolve 时普通 Dictionary 并发写不安全。
    /// 修复后应全部命中同一 provider 实例且无异常。
    /// </summary>
    [Fact]
    public async Task Router_ConcurrentResolve_IsSafe()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = new FileStoreRouter([local, s3], new FileStorageOptions { Default = "local" });

        var tasks = Enumerable.Range(0, 64).Select(async _ =>
        {
            await using var input = new MemoryStream(new byte[] { 1 });
            await router.UploadAsync("x.txt", "text/plain", input);
        });
        await Task.WhenAll(tasks);

        Assert.Equal(64, local.UploadCount);
        Assert.Equal(0, s3.UploadCount);
    }
}
