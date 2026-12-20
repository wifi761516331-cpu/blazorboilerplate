using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.Clustering;
using BlazorBoilerplate.Clustering.Idempotency;
using BlazorBoilerplate.Clustering.Locking;
using BlazorBoilerplate.Clustering.ModuleSync;
using Xunit;

namespace BlazorBoilerplate.Clustering.Tests;

public sealed class ClusteringPrimitivesTests
{
    [Fact]
    public async Task InMemoryDistributedLock_EnforcesMutualExclusion_AndAllowsReacquireAfterDispose()
    {
        var locker = new InMemoryDistributedLock();

        var first = await locker.TryAcquireAsync("order:1001", TimeSpan.FromSeconds(5));
        Assert.NotNull(first);
        Assert.True(first!.IsAcquired);

        // 持有期间其他调用方无法获取
        var second = await locker.TryAcquireAsync("order:1001", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(50));
        Assert.Null(second);

        // 释放后可重新获取
        await first.DisposeAsync();
        Assert.False(first.IsAcquired);

        var third = await locker.TryAcquireAsync("order:1001", TimeSpan.FromSeconds(5));
        Assert.NotNull(third);
        await third!.DisposeAsync();
    }

    [Fact]
    public async Task InMemoryDistributedLock_ExpiredLockCanBeTakenOver_AndOldOwnerCannotReleaseNewLock()
    {
        var locker = new InMemoryDistributedLock();

        var oldHandle = await locker.TryAcquireAsync("stock:sku-1", TimeSpan.FromMilliseconds(60));
        Assert.NotNull(oldHandle);

        await Task.Delay(100);

        // 旧锁过期后新持有者接管
        var newHandle = await locker.TryAcquireAsync("stock:sku-1", TimeSpan.FromSeconds(5));
        Assert.NotNull(newHandle);

        // 旧持有者延迟释放不得误删新持有者的锁
        await oldHandle!.DisposeAsync();

        var contender = await locker.TryAcquireAsync("stock:sku-1", TimeSpan.FromSeconds(5));
        Assert.Null(contender);

        await newHandle!.DisposeAsync();
    }

    [Fact]
    public async Task InMemoryIdempotencyStore_ExecutesOnce_AndReleasesOnFailureForRetry()
    {
        var store = new InMemoryIdempotencyStore(NullLogger<InMemoryIdempotencyStore>.Instance);
        var count = 0;

        // 第一次执行抛出异常 → 应释放占位，允许后续重试
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.ExecuteOnceAsync("cap:order:1", TimeSpan.FromMinutes(5), _ =>
            {
                count++;
                throw new InvalidOperationException("模拟下游瞬时异常");
            }));
        Assert.Equal(1, count);

        // 重试成功 → 保留占位
        var executed = await store.ExecuteOnceAsync("cap:order:1", TimeSpan.FromMinutes(5), _ =>
        {
            count++;
            return Task.CompletedTask;
        });
        Assert.True(executed);
        Assert.Equal(2, count);

        // 重复投递 → 幂等跳过
        var duplicateExecuted = await store.ExecuteOnceAsync("cap:order:1", TimeSpan.FromMinutes(5), _ =>
        {
            count++;
            return Task.CompletedTask;
        });
        Assert.False(duplicateExecuted);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task AddResilientServiceClient_RetriesTransientHttp503_AndSucceeds()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Resilience:MaxRetryAttempts"] = "2",
                ["Resilience:RetryDelayMs"] = "50",
                ["Resilience:AttemptTimeoutSeconds"] = "5",
                ["Resilience:TotalRequestTimeoutSeconds"] = "15"
            })
            .Build();

        var handler = new FlakyHttpMessageHandler(failCount: 2);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddClustering(config);
        services.AddObservability(config, "test-service");
        services.AddResilientServiceClient("downstream", config, c => c.BaseAddress = new Uri("http://downstream.local"))
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        await using var sp = services.BuildServiceProvider();
        Assert.Equal("in-memory", sp.GetRequiredService<IDistributedLock>().Mode);
        Assert.Equal("in-memory", sp.GetRequiredService<IDistributedIdempotencyStore>().Mode);
        Assert.False(sp.GetRequiredService<IClusterModuleSync>().IsClusterEnabled);

        var factory = sp.GetRequiredService<IHttpClientFactory>();
        var client = factory.CreateClient("downstream");
        using var resp = await client.GetAsync("/ping");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(3, handler.Attempts);
    }

    [Fact]
    public void ModulePackageExtractor_ExtractsNestedPackage_AndBlocksPathTraversal()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "bb-mod-extract-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var m = zip.CreateEntry("wrapped/manifest.json");
                    using (var w = new StreamWriter(m.Open())) w.Write("{\"id\":\"demo\",\"version\":\"1.0.0\"}");
                    var d = zip.CreateEntry("wrapped/assets/style.css");
                    using (var w = new StreamWriter(d.Open())) w.Write("body{}");
                }
                ms.Position = 0;
                ModulePackageExtractor.ExtractToModuleDirectory(ms, tempRoot, "demo", "1.0.0");
            }

            Assert.True(File.Exists(Path.Combine(tempRoot, "demo", "1.0.0", "manifest.json")));
            Assert.True(File.Exists(Path.Combine(tempRoot, "demo", "1.0.0", "assets", "style.css")));

            using var evilMs = new MemoryStream();
            using (var zip = new ZipArchive(evilMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                var m = zip.CreateEntry("manifest.json");
                using (var w = new StreamWriter(m.Open())) w.Write("{\"id\":\"evil\",\"version\":\"1.0.0\"}");
                var bad = zip.CreateEntry("../../escape.txt");
                using (var w = new StreamWriter(bad.Open())) w.Write("pwn");
            }
            evilMs.Position = 0;

            Assert.Throws<InvalidOperationException>(() =>
                ModulePackageExtractor.ExtractToModuleDirectory(evilMs, tempRoot, "evil", "1.0.0"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class FlakyHttpMessageHandler(int failCount) : HttpMessageHandler
    {
        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Attempts <= failCount)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("pong") });
        }
    }
}
