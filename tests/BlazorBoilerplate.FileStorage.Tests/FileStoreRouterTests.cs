using System.Text.Json;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.FileStorage;
using Xunit;

namespace BlazorBoilerplate.FileStorage.Tests;

/// <summary>轻量 stub provider，仅记录被路由到哪个 provider。</summary>
internal sealed class StubStore(string provider) : IFileStore
{
    public string DefaultProvider => provider;
    public int UploadCount { get; private set; }
    public int DownloadCount { get; private set; }
    public int DeleteCount { get; private set; }

    public Task<FileRef> UploadAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null,
        ExternalFileDescriptor? externalFile = null, CancellationToken ct = default)
    {
        UploadCount++;
        return Task.FromResult(new FileRef(key ?? "k", DefaultProvider, fileName, contentType, content.Length));
    }

    public Task<Stream?> DownloadAsync(FileRef file, CancellationToken ct = default)
    {
        DownloadCount++;
        return Task.FromResult<Stream?>(new MemoryStream());
    }

    public Task DeleteAsync(FileRef file, CancellationToken ct = default) { DeleteCount++; return Task.CompletedTask; }
    public Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default) => Task.FromResult(true);
    public string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null) => $"{DefaultProvider}://{file.Key}";
}

/// <summary>记录发布调用的频道总线，用于验证"只有带登记参数的上传才发事件"。</summary>
internal sealed class RecordingChannelBus : IChannelBus
{
    public List<(string Channel, string Message)> Published { get; } = [];

    public Task PublishAsync(string channel, string message, CancellationToken cancellationToken = default)
    {
        Published.Add((channel, message));
        return Task.CompletedTask;
    }

    public Task<IChannelSubscription> SubscribeAsync(string channelPrefix,
        Func<string, string, Task> handler, string? moduleId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IChannelSubscription>(new NoopSubscription());

    public void UnsubscribeModule(string moduleId) { }

    private sealed class NoopSubscription : IChannelSubscription
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public class FileStoreRouterTests
{
    private static FileStoreRouter BuildRouter(string defaultProvider = "local", params IFileStore[] stores)
    {
        var options = new FileStorageOptions { Default = defaultProvider };
        return new FileStoreRouter(stores, options);
    }

    [Fact]
    public async Task Upload_UsesDefaultProvider_WhenNotSpecified()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("s3", local, s3);
        await using var input = new MemoryStream(new byte[] { 1 });

        var file = await router.UploadAsync("x.txt", "text/plain", input);

        Assert.Equal("s3", file.Provider);
        Assert.Equal(1, s3.UploadCount);
        Assert.Equal(0, local.UploadCount);
    }

    [Fact]
    public async Task Upload_RespectsExplicitProvider()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("local", local, s3);
        await using var input = new MemoryStream(new byte[] { 1 });

        var file = await router.UploadAsync("x.txt", "text/plain", input, provider: "s3");

        Assert.Equal("s3", file.Provider);
        Assert.Equal(1, s3.UploadCount);
    }

    [Fact]
    public async Task DownloadDelete_RouteByFileProvider_NotDefault()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("s3", local, s3);
        var oldLocalFile = new FileRef("old.txt", "local", "old", "text/plain", 1);

        await router.DownloadAsync(oldLocalFile);
        await router.DeleteAsync(oldLocalFile);

        Assert.Equal(1, local.DownloadCount);
        Assert.Equal(1, local.DeleteCount);
        Assert.Equal(0, s3.DownloadCount);
        Assert.Equal(0, s3.DeleteCount);
        Assert.Equal("local://old.txt", router.GetPublicUrl(oldLocalFile));
    }

    [Fact]
    public async Task Upload_PublishesWithDefaults_WithoutDescriptor()
    {
        var bus = new RecordingChannelBus();
        var router = new FileStoreRouter([new StubStore("local")], new FileStorageOptions(), bus);
        await using var input = new MemoryStream(new byte[] { 1 });

        var file = await router.UploadAsync("x.txt", "text/plain", input);

        var published = Assert.Single(bus.Published);
        Assert.StartsWith("sf:files/register/files/", published.Channel);
        using var payload = JsonDocument.Parse(published.Message);
        Assert.Equal("x.txt", payload.RootElement.GetProperty("name").GetString());
        Assert.Equal("files", payload.RootElement.GetProperty("sourceModule").GetString());
        Assert.Equal(file.Key, payload.RootElement.GetProperty("storageKey").GetString());
        Assert.True(Guid.TryParse(payload.RootElement.GetProperty("id").GetString(), out _));
    }

    [Fact]
    public async Task Upload_PublishesWithGivenDescriptor_WhenProvided()
    {
        var bus = new RecordingChannelBus();
        var router = new FileStoreRouter([new StubStore("local")], new FileStorageOptions(), bus);
        var id = Guid.NewGuid();
        await using var input = new MemoryStream(new byte[] { 1, 2, 3 });

        var file = await router.UploadAsync("avatar.png", "image/png", input,
            externalFile: new ExternalFileDescriptor(id, "avatar", "用户头像.png", "user-1"));

        var published = Assert.Single(bus.Published);
        Assert.Equal($"sf:files/register/avatar/{id:N}", published.Channel);
        using var payload = JsonDocument.Parse(published.Message);
        Assert.Equal(file.Key, payload.RootElement.GetProperty("storageKey").GetString());
        Assert.Equal("avatar", payload.RootElement.GetProperty("sourceModule").GetString());
        Assert.Equal(file.SizeBytes, payload.RootElement.GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public void Constructor_Throws_WhenDefaultProviderNotRegistered()
    {
        var local = new StubStore("local");
        Assert.Throws<InvalidOperationException>(() => BuildRouter("s3", local));
    }
}
