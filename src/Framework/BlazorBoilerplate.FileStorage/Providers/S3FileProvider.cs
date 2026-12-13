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

        var config = new AmazonS3Config
        {
            RegionEndpoint = string.IsNullOrWhiteSpace(s3.Region)
                ? RegionEndpoint.USEast1
                : RegionEndpoint.GetBySystemName(s3.Region),
            ForcePathStyle = s3.ForcePathStyle,
        };
        if (!string.IsNullOrWhiteSpace(s3.ServiceUrl))
            config.ServiceURL = s3.ServiceUrl;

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

    public async Task<FileRef> SaveAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null, CancellationToken ct = default)
    {
        var storageKey = string.IsNullOrWhiteSpace(key) ? LocalFileProvider.NewKey(fileName) : key;
        // 与 Local 一致：用计数流统计真实上传字节数，不可 seek 流也能拿到准确 SizeBytes。
        var counting = new CountingReadStream(content);
        var request = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = storageKey,
            InputStream = counting,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            AutoCloseStream = false,
        };
        await _client.PutObjectAsync(request, ct);
        return new FileRef(storageKey, ProviderName, fileName, contentType, counting.BytesRead);
    }

    public async Task<Stream?> OpenAsync(FileRef file, CancellationToken ct = default)
    {
        try
        {
            var response = await _client.GetObjectAsync(_bucket, file.Key, ct);
            return response.ResponseStream;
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
}
