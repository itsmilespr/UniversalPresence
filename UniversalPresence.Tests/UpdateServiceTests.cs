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

    [Fact]
    public void ReadsABetaTagWithSuffix()
    {
        var root = Release("""
            {
              "tag_name": "v1.14.0-beta.1",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/app.exe" }
              ]
            }
            """);

        var info = UpdateService.ParseReleaseCore(
            root,
            new Version(1, 13, 1),
            "UniversalPresence.exe",
            log: null);

        Assert.NotNull(info);
        Assert.Equal(new Version(1, 14, 0), info!.Version);
        Assert.Equal("v1.14.0-beta.1", info.Tag);
        Assert.Equal("beta.1", info.PreRelease);
    }

    [Fact]
    public void UpdatesFromBetaToNewerBetaAndToStable()
    {
        var beta2 = Release("""
            {
              "tag_name": "v1.14.0-beta.2",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/beta2.exe" }
              ]
            }
            """);

        var stable = Release("""
            {
              "tag_name": "v1.14.0",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/stable.exe" }
              ]
            }
            """);

        var beta1 = Release("""
            {
              "tag_name": "v1.14.0-beta.1",
              "assets": [
                { "name": "UniversalPresence.exe", "browser_download_url": "https://example.test/beta1.exe" }
              ]
            }
            """);

        // beta.1 -> beta.2
        Assert.NotNull(UpdateService.ParseReleaseCore(
            beta2, new Version(1, 14, 0), "UniversalPresence.exe", log: null, currentPreRelease: "beta.1"));

        // beta.2 -> 1.14.0 estable
        Assert.NotNull(UpdateService.ParseReleaseCore(
            stable, new Version(1, 14, 0), "UniversalPresence.exe", log: null, currentPreRelease: "beta.2"));

        // 1.14.0 estable no baja a beta.1 ni a sí misma
        Assert.Null(UpdateService.ParseReleaseCore(
            beta1, new Version(1, 14, 0), "UniversalPresence.exe", log: null, currentPreRelease: ""));
        Assert.Null(UpdateService.ParseReleaseCore(
            beta1, new Version(1, 14, 0), "UniversalPresence.exe", log: null, currentPreRelease: "beta.1"));
    }

    [Fact]
    public void OrdersPreReleasesNumericallyBeforeStable()
    {
        var v14 = new Version(1, 14, 0);

        Assert.True(UpdateService.CompareVersions(v14, "beta.10", v14, "beta.2") > 0);
        Assert.True(UpdateService.CompareVersions(v14, "", v14, "beta.10") > 0);
        Assert.Equal(0, UpdateService.CompareVersions(v14, "beta.2", v14, "beta.2"));
    }

    private static JsonElement Release(string json) =>
        JsonDocument.Parse(json).RootElement.Clone();
}
