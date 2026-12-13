using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.FileStorage;
using Xunit;

namespace BlazorBoilerplate.FileStorage.Tests;

/// <summary>轻量 stub provider，仅记录被路由到哪个 provider。</summary>
internal sealed class StubStore(string provider) : IFileStore
{
    public string DefaultProvider => provider;
    public int SaveCount { get; private set; }
    public int OpenCount { get; private set; }
    public int DeleteCount { get; private set; }

    public Task<FileRef> SaveAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null, CancellationToken ct = default)
    {
        SaveCount++;
        return Task.FromResult(new FileRef(key ?? "k", DefaultProvider, fileName, contentType, content.Length));
    }

    public Task<Stream?> OpenAsync(FileRef file, CancellationToken ct = default)
    {
        OpenCount++;
        return Task.FromResult<Stream?>(new MemoryStream());
    }

    public Task DeleteAsync(FileRef file, CancellationToken ct = default) { DeleteCount++; return Task.CompletedTask; }
    public Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default) => Task.FromResult(true);
    public string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null) => $"{DefaultProvider}://{file.Key}";
}

public class FileStoreRouterTests
{
    private static FileStoreRouter BuildRouter(string defaultProvider = "local", params IFileStore[] stores)
    {
        var options = new FileStorageOptions { Default = defaultProvider };
        return new FileStoreRouter(stores, options);
    }

    [Fact]
    public async Task Save_UsesDefaultProvider_WhenNotSpecified()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("s3", local, s3);
        await using var input = new MemoryStream(new byte[] { 1 });

        var file = await router.SaveAsync("x.txt", "text/plain", input);

        Assert.Equal("s3", file.Provider);
        Assert.Equal(1, s3.SaveCount);
        Assert.Equal(0, local.SaveCount);
    }

    [Fact]
    public async Task Save_RespectsExplicitProvider()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("local", local, s3);
        await using var input = new MemoryStream(new byte[] { 1 });

        var file = await router.SaveAsync("x.txt", "text/plain", input, provider: "s3");

        Assert.Equal("s3", file.Provider);
        Assert.Equal(1, s3.SaveCount);
    }

    [Fact]
    public async Task OpenDelete_RouteByFileProvider_NotDefault()
    {
        var local = new StubStore("local");
        var s3 = new StubStore("s3");
        var router = BuildRouter("s3", local, s3);
        var oldLocalFile = new FileRef("old.txt", "local", "old", "text/plain", 1);

        await router.OpenAsync(oldLocalFile);
        await router.DeleteAsync(oldLocalFile);

        Assert.Equal(1, local.OpenCount);
        Assert.Equal(1, local.DeleteCount);
        Assert.Equal(0, s3.OpenCount);
        Assert.Equal(0, s3.DeleteCount);
        Assert.Equal("local://old.txt", router.GetPublicUrl(oldLocalFile));
    }

    [Fact]
    public void Constructor_Throws_WhenDefaultProviderNotRegistered()
    {
        var local = new StubStore("local");
        Assert.Throws<InvalidOperationException>(() => BuildRouter("s3", local));
    }
}
