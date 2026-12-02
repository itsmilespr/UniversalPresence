using System.Text.Json;
using UniversalPresence.Infrastructure;
using Xunit;

namespace UniversalPresence.Tests;

public class UpdateServiceTests
{
    [Fact]
    public void ReadsTheAssetUrlSizeAndSha256()
    {
        var root = Release("""
            {
              "tag_name": "v1.11.0",
              "assets": [
                {
                  "name": "UniversalPresence.exe",
                  "browser_download_url": "https://example.test/app.exe",
                  "size": 90000000,
                  "digest": "sha256:ABCDEF"
                }
              ]
            }
            """);

        var info = UpdateService.ParseReleaseCore(
            root,
            new Version(1, 10, 0),
            "UniversalPresence.exe",
            log: null);

        Assert.NotNull(info);
        Assert.Equal(new Version(1, 11, 0), info!.Version);
        Assert.Equal("v1.11.0", info.Tag);
        Assert.Equal("https://example.test/app.exe", info.DownloadUrl);
        Assert.Equal(90_000_000, info.Size);
        Assert.Equal("abcdef", info.Sha256);
    }

    [Fact]
    public void IgnoresTheSameOrAnOlderVersion()
    {
        var root = Release("""
            {
              "tag_name": "v1.10.0",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/app.exe" }
              ]
            }
            """);

        Assert.Null(UpdateService.ParseReleaseCore(
            root,
            new Version(1, 10, 0),
            "UniversalPresence.exe",
            log: null));
    }

    [Fact]
    public void RequiresTheConfiguredAssetName()
    {
        var root = Release("""
            {
              "tag_name": "v1.11.0",
              "assets": [
                { "name": "installer.msi", "browser_download_url": "https://example.test/app.msi" }
              ]
            }
            """);

        Assert.Null(UpdateService.ParseReleaseCore(
            root,
            new Version(1, 10, 0),
            "UniversalPresence.exe",
            log: null));
    }

    [Fact]
    public void ReturnsNullWhenTheTagIsNotAVersion()
    {
        var root = Release("""
            {
              "tag_name": "nightly",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/app.exe" }
              ]
            }
            """);

        Assert.Null(UpdateService.ParseReleaseCore(
            root,
            new Version(1, 10, 0),
            "UniversalPresence.exe",
            log: null));
    }

    private static JsonElement Release(string json) =>
        JsonDocument.Parse(json).RootElement.Clone();
}
