using System.Net;
using DiceTycoon.Server.Tests.Infrastructure;

namespace DiceTycoon.Server.Tests;

/// <summary>热更新文件：服务器把 Server:HotUpdateRoot 目录作为静态文件提供在 /hotupdate/ 下（docs/HotUpdate.md）</summary>
public sealed class HotUpdateFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dicetycoon-hotupdate-{Guid.NewGuid():N}");

    public HotUpdateFilesTests()
    {
        var dir = Path.Combine(_root, "Android", "DefaultPackage");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "DefaultPackage.version"), "2026-12-18-001");
        File.WriteAllBytes(Path.Combine(dir, "0123abcd.bundle"), [1, 2, 3]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public async Task ServesBundles_AnyExtension()
    {
        await using var f = new TestServerFactory { HotUpdateRoot = _root };
        using var http = f.CreateClient();

        var resp = await http.GetAsync("/hotupdate/Android/DefaultPackage/0123abcd.bundle");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal([1, 2, 3], await resp.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task VersionFile_IsNotCached()
    {
        await using var f = new TestServerFactory { HotUpdateRoot = _root };
        using var http = f.CreateClient();

        var resp = await http.GetAsync("/hotupdate/Android/DefaultPackage/DefaultPackage.version");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("2026-12-18-001", await resp.Content.ReadAsStringAsync());
        Assert.True(resp.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task MissingFile_Is404_AndNoDirectoryBrowsing()
    {
        await using var f = new TestServerFactory { HotUpdateRoot = _root };
        using var http = f.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hotupdate/Android/DefaultPackage/nope.bundle")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hotupdate/Android/DefaultPackage/")).StatusCode);
    }

    [Fact]
    public async Task MissingRootDirectory_ServerStillStarts()
    {
        await using var f = new TestServerFactory { HotUpdateRoot = Path.Combine(_root, "not-exists") };
        using var http = f.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/hotupdate/Android/DefaultPackage/DefaultPackage.version")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/")).StatusCode);
    }
}
