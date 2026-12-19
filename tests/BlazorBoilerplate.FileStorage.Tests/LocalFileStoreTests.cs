using BlazorBoilerplate.Abstractions.FileStorage;
using BlazorBoilerplate.FileStorage;
using Xunit;

namespace BlazorBoilerplate.FileStorage.Tests;

public class LocalFileProviderTests
{
    private static string NewTempDir() =>
        Path.Combine(Path.GetTempPath(), "sf-fs-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveOpenDelete_RoundTrips()
    {
        var dir = NewTempDir();
        try
        {
            var store = new LocalFileProvider(dir, "files");
            var bytes = new byte[] { 1, 2, 3, 4, 5 };
            await using var input = new MemoryStream(bytes);

            var file = await store.UploadAsync("photo.png", "image/png", input);

            Assert.Equal("local", file.Provider);
            Assert.EndsWith(".png", file.Key);
            Assert.True(await store.ExistsAsync(file));

            await using (var opened = await store.DownloadAsync(file))
            {
                Assert.NotNull(opened);
                using var buffer = new MemoryStream();
                await opened!.CopyToAsync(buffer);
                Assert.Equal(bytes, buffer.ToArray());
            }

            await store.DeleteAsync(file);
            Assert.False(await store.ExistsAsync(file));
            Assert.Null(await store.DownloadAsync(file));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Save_WithExplicitKey_UsesThatKey()
    {
        var dir = NewTempDir();
        try
        {
            var store = new LocalFileProvider(dir, "files");
            await using var input = new MemoryStream(new byte[] { 9 });
            var file = await store.UploadAsync("a.txt", "text/plain", input, key: "fixed.txt");
            Assert.Equal("fixed.txt", file.Key);
            Assert.True(File.Exists(Path.Combine(dir, "files", "fixed.txt")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("..\\x")]
    [InlineData("/absolute.txt")]
    [InlineData("a/../b.txt")]
    public void ResolveSafePath_RejectsTraversal(string key)
    {
        var store = new LocalFileProvider(NewTempDir(), "files");
        Assert.Throws<InvalidOperationException>(() => store.DownloadAsync(new FileRef(key, "local", "x", "text/plain", 1)).GetAwaiter().GetResult());
    }

    [Fact]
    public async Task ResolveSafePath_AllowsMultiSegmentKey()
    {
        var dir = NewTempDir();
        try
        {
            var store = new LocalFileProvider(dir, "files");
            FileRef file;
            await using (var input = new MemoryStream(new byte[] { 7 }))
            {
                file = await store.UploadAsync("nested.txt", "text/plain", input, key: "2026/12/nested.txt");
            }
            Assert.True(File.Exists(Path.Combine(dir, "files", "2026", "12", "nested.txt")));
            await using (var opened = await store.DownloadAsync(file))
            {
                Assert.NotNull(opened);
            }
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void GetPublicUrl_ContainsKey()
    {
        var store = new LocalFileProvider(NewTempDir(), "files");
        var url = store.GetPublicUrl(new FileRef("abc.txt", "local", "a", "text/plain", 1));
        Assert.Contains("abc.txt", url!);
        Assert.StartsWith("/api/files/blob/", url!);
    }
}
