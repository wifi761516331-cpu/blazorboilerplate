namespace BlazorBoilerplate.ModuleRuntime.Caching;

/// <summary>进程级缓存配置（appsettings: BlazorBoilerplate:Caching）。</summary>
public sealed class CacheManagerOptions
{
    public const string SectionName = "BlazorBoilerplate:Caching";

    public bool Enabled { get; set; } = true;

    public TimeSpan DefaultExpiration { get; set; } = TimeSpan.FromMinutes(5);
}
