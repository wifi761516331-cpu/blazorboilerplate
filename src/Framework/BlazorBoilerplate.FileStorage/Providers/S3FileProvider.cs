using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.FileStorage;

/// <summary>
/// S3 实现：兼容 AWS / MinIO / R2（自定义 ServiceUrl + ForcePathStyle）。
/// key 直接用 {guid}{ext}，扁平存放避免前缀热点。
/// 凭据留空时走 AWS 默认凭据链（环境变量 / 实例角色）。
/// </summary>
public sealed class S3FileProvider : IFileStore, IDisposable
{
    public const string ProviderName = "s3";

    private readonly IAmazonS3 _client;
    private readonly string _bucket;

    public S3FileProvider(IOptions<FileStorageOptions> options)
    {
        var s3 = options.Value.S3;
        _bucket = s3.Bucket;

        var region = string.IsNullOrWhiteSpace(s3.Region) ? "us-east-1" : s3.Region.Trim();
        var config = new AmazonS3Config
        {
            ForcePathStyle = s3.ForcePathStyle,
        };
        if (!string.IsNullOrWhiteSpace(s3.ServiceUrl))
        {
            // AWSSDK 中设置 ServiceURL 会清空 RegionEndpoint，必须显式设置 AuthenticationRegion 保证 SigV4 签名正确
            config.ServiceURL = s3.ServiceUrl;
            config.AuthenticationRegion = region;
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        _client = string.IsNullOrWhiteSpace(s3.AccessKey)
            ? new AmazonS3Client(config)                                   // 默认凭据链
            : new AmazonS3Client(s3.AccessKey, s3.SecretKey, config);
    }

    /// <summary>供测试注入 mock 客户端。</summary>
    public S3FileProvider(IAmazonS3 client, string bucket)
    {
        _client = client;
        _bucket = bucket;
    }

    public string DefaultProvider => ProviderName;

    public async Task<FileRef> UploadAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null,
        ExternalFileDescriptor? externalFile = null, CancellationToken ct = default)
    {
        var storageKey = string.IsNullOrWhiteSpace(key) ? LocalFileProvider.NewKey(fileName) : ValidateKey(key);

        // AWSSDK.S3 PutObject 计算签名要求输入流可 Seek 或明确 ContentLength：
        // - 可 Seek 流（如 MemoryStream / FileStream）：直接上传，零拷贝；
        // - 不可 Seek 流（如 HTTP multipart IFormFile.OpenReadStream）：先落临时文件（DeleteOnClose 自动清理），
        //   既拿到准确长度又不占大内存，彻底避免 "Could not determine content length"。
        Stream uploadStream = content;
        FileStream? tempBuffer = null;
        long sizeBytes;

        try
        {
            if (content.CanSeek)
            {
                sizeBytes = Math.Max(0, content.Length - content.Position);
            }
            else
            {
                tempBuffer = new FileStream(
                    Path.Combine(Path.GetTempPath(), $"bb-s3-{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 81920,
                    FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await content.CopyToAsync(tempBuffer, ct);
                tempBuffer.Position = 0;
                uploadStream = tempBuffer;
                sizeBytes = tempBuffer.Length;
            }

            var request = new PutObjectRequest
            {
                BucketName = _bucket,
                Key = storageKey,
                InputStream = uploadStream,
                ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
                AutoCloseStream = false,
            };
            request.Headers.ContentLength = sizeBytes;

            await _client.PutObjectAsync(request, ct);
            return new FileRef(storageKey, ProviderName, fileName, contentType, sizeBytes);
        }
        finally
        {
            if (tempBuffer is not null)
                await tempBuffer.DisposeAsync();
        }
    }

    public async Task<Stream?> DownloadAsync(FileRef file, CancellationToken ct = default)
    {
        try
        {
            var response = await _client.GetObjectAsync(_bucket, file.Key, ct);
            return new ResponseOwningStream(response);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(FileRef file, CancellationToken ct = default)
    {
        try
        {
            await _client.DeleteObjectAsync(_bucket, file.Key, ct);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // 删除幂等：不存在视为成功
        }
    }

    public async Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default)
    {
        try
        {
            await _client.GetObjectMetadataAsync(_bucket, file.Key, ct);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null)
    {
        if (string.IsNullOrWhiteSpace(_bucket))
            return null;
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = file.Key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(expiresIn ?? TimeSpan.FromHours(1)),
        };
        return _client.GetPreSignedURL(request);
    }

    public void Dispose() => _client.Dispose();

    private static string ValidateKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..") ||
            storageKey.StartsWith('/') || storageKey.Contains('\\'))
            throw new InvalidOperationException("非法文件存储键。");
        return storageKey;
    }

    /// <summary>包装 S3 ResponseStream，确保调用方释放流时同步释放底层 GetObjectResponse（防 HTTP 连接泄漏）。</summary>
    private sealed class ResponseOwningStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;
        private bool _disposed;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => _inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => _inner.ReadAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;
                _inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                await _inner.DisposeAsync();
                response.Dispose();
            }
            await base.DisposeAsync();
        }
    }
}
