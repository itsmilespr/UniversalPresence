using UniversalPresence.Configuration;
using UniversalPresence.Core;
using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

public class ActivityFactoryTests
{
    private static MediaSnapshot Track() => new()
    {
        AppUserModelId = "test",
        PlayerName = "TestPlayer",
        Title = "Song",
        Artist = "Various Artists",
        Status = PlaybackState.Playing,
        CapturedAt = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMinutes(3),
        Position = TimeSpan.FromSeconds(30),
    };

    [Fact]
    public void UsesTheFullArtistListWhenAvailable()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });

        var activity = factory.Create(Track() with
        {
            ArtistDisplay = "Post Malone, Jelly Roll",
        });

        Assert.Equal("Post Malone, Jelly Roll", activity?.State);
    }

    [Fact]
    public void PadsOneCharacterFieldsForDiscord()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });

        var activity = factory.Create(Track() with { Title = "A", Artist = "B" });

        Assert.Equal(2, activity?.Details?.Length);
        Assert.Equal(2, activity?.State?.Length);
    }

    [Fact]
    public void TruncationDoesNotSplitSurrogatePairs()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });
        var title = new string('a', 126) + "😀" + "bbb";

        var activity = factory.Create(Track() with { Title = title });
        var details = activity?.Details;

        Assert.NotNull(details);
        Assert.True(details!.Length <= 128);
        Assert.False(char.IsHighSurrogate(details[^2]) || char.IsLowSurrogate(details[^2]));
    }

    [Fact]
    public void CoverOverrideWinsOverTheExtractedExternalUrl()
    {
        var options = new AppOptions { Language = "en" };
        options.Artwork.Mode = "ExternalUrl";
        options.Artwork.ExternalUrlBase = "https://example.com/covers";

        var factory = new ActivityFactory(options);

        var activity = factory.Create(Track() with
        {
            Artwork = new ArtworkInfo("/tmp/cover.jpg", "cover.jpg", "image/jpeg", "hash", 100),
            ArtworkDecision = "override",
            PublicArtworkUrl = "https://example.com/covers/override-1234.jpg",
        });

        Assert.Equal("https://example.com/covers/override-1234.jpg", activity?.Assets?.LargeImage);
    }

    [Fact]
    public void UsesTheSiteOrProgramIconForBrowsersByDefault()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });

        var activity = factory.Create(Track() with
        {
            IsBrowser = true,
            ProgramIconUrl = "https://example.com/site.png",
        });

        Assert.Equal("https://example.com/site.png", activity?.Assets?.SmallImage);
    }

    [Fact]
    public void CanPreferTheApplicationIconForBrowsers()
    {
        var factory = new ActivityFactory(new AppOptions
        {
            Language = "en",
            BrowserIconSource = "Application",
        });

        var activity = factory.Create(Track() with
        {
            IsBrowser = true,
            ProgramIconUrl = "https://example.com/site.png",
        });

        Assert.NotEqual("https://example.com/site.png", activity?.Assets?.SmallImage);
    }

    [Theory]
    [InlineData("Website")]
    [InlineData("Browser")]
    [InlineData("Application")]
    public void NativePlayersKeepTheirProgramIconWhateverTheBrowserOptionSays(string browserIconSource)
    {
        var factory = new ActivityFactory(new AppOptions
        {
            Language = "en",
            BrowserIconSource = browserIconSource,
        });

        var activity = factory.Create(Track() with
        {
            IsBrowser = false,
            PlayerName = "Mornye",
            PlayerExecutable = "C:\\Apps\\Mornye\\mornye.exe",
            ProgramIconUrl = "https://example.com/mornye.png",
        });

        Assert.Equal("https://example.com/mornye.png", activity?.Assets?.SmallImage);
    }

    [Fact]
    public void BrowserIconSourceFallsBackToWebsite()
    {
        var options = new AppOptions { BrowserIconSource = "  nope  " };
        options.Normalize();

        Assert.Equal("Website", options.BrowserIconSource);
    }
}
