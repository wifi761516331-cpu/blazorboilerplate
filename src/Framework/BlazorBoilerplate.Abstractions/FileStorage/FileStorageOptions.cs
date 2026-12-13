namespace BlazorBoilerplate.Abstractions.FileStorage;

/// <summary>平台文件存储配置（配置节 BlazorBoilerplate:FileStorage）。</summary>
public sealed class FileStorageOptions
{
    public const string SectionName = "BlazorBoilerplate:FileStorage";

    /// <summary>默认 provider：local / s3。</summary>
    public string Default { get; set; } = "local";

    public LocalOptions Local { get; set; } = new();
    public S3Options S3 { get; set; } = new();

    public sealed class LocalOptions
    {
        /// <summary>根目录，相对 SetupService.DataDirectory。</summary>
        public string RootPath { get; set; } = "files";
    }

    public sealed class S3Options
    {
        /// <summary>自定义端点（MinIO/R2）；空=AWS 默认端点。</summary>
        public string ServiceUrl { get; set; } = "";
        public string Bucket { get; set; } = "";
        public string Region { get; set; } = "us-east-1";
        /// <summary>显式访问键；空=走 AWS 默认凭据链（环境变量/实例角色）。</summary>
        public string AccessKey { get; set; } = "";
        public string SecretKey { get; set; } = "";
        /// <summary>MinIO/R2 需设为 true（path-style 寻址）。</summary>
        public bool ForcePathStyle { get; set; }
    }
}
