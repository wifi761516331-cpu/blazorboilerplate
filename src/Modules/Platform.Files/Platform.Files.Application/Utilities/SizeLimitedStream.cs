using BlazorBoilerplate.Core;

namespace Platform.Files.Application;

/// <summary>
/// 写入上限包装流：透传读取并在累计字节超过上限时抛 DomainRuleException。
/// 用于流式上传的大小限制——不可 seek 流的 Length 不可用，必须在读取过程中真实计数，
/// 防止超大文件绕过"开头 Length 检查"直接落盘。
/// </summary>
internal sealed class SizeLimitedStream(Stream inner, long maxBytes, int maxMb) : Stream
{
    private long _read;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    private void Account(int n)
    {
        if (n <= 0) return;
        _read += n;
        if (_read > maxBytes)
            throw new DomainRuleException($"文件大小超过系统限制（最大 {maxMb} MB）。");
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var n = inner.Read(buffer, offset, count);
        Account(n);
        return n;
    }

    public override int Read(Span<byte> buffer)
    {
        var n = inner.Read(buffer);
        Account(n);
        return n;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
    {
        var n = await inner.ReadAsync(buffer, offset, count, ct);
        Account(n);
        return n;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var n = await inner.ReadAsync(buffer, ct);
        Account(n);
        return n;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
