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
    public void PlayCountOneDoesNotShowACounter()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });

        var activity = factory.Create(Track() with { PlayCount = 1 });

        Assert.Equal("Various Artists", activity?.State);
        Assert.DoesNotContain("×", activity?.State ?? "");
    }

    [Fact]
    public void PlayCountTwoAppendsTimesTwoToState()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });

        var activity = factory.Create(Track() with { PlayCount = 2 });

        Assert.Equal("Song", activity?.Details);
        Assert.Equal("Various Artists · ×2", activity?.State);
        Assert.Equal("TestPlayer", activity?.Assets?.SmallText);
        Assert.Equal("Various Artists", activity?.Assets?.LargeText);
    }

    [Fact]
    public void PlayCountThreeAppendsTimesThreeWithoutChangingOtherFields()
    {
        var factory = new ActivityFactory(new AppOptions { Language = "en" });
        var capturedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var track = Track() with { CapturedAt = capturedAt };

        var plain = factory.Create(track);
        var repeated = factory.Create(track with { PlayCount = 3 });

        Assert.Contains("×3", repeated?.State);
        Assert.Equal("Various Artists · ×3", repeated?.State);
        Assert.Equal(plain?.Name, repeated?.Name);
        Assert.Equal(plain?.Type, repeated?.Type);
        Assert.Equal(plain?.Details, repeated?.Details);
        Assert.Equal(plain?.StatusDisplayType, repeated?.StatusDisplayType);
        Assert.Equal(plain?.Assets?.LargeText, repeated?.Assets?.LargeText);
        Assert.Equal(plain?.Assets?.SmallText, repeated?.Assets?.SmallText);
        Assert.Equal(plain?.Assets?.LargeImage, repeated?.Assets?.LargeImage);
        Assert.Equal(plain?.Assets?.SmallImage, repeated?.Assets?.SmallImage);
        Assert.Equal(plain?.Timestamps?.Start, repeated?.Timestamps?.Start);
        Assert.Equal(plain?.Timestamps?.End, repeated?.Timestamps?.End);
    }

    [Fact]
    public void BrowserIconSourceFallsBackToWebsite()
    {
        var options = new AppOptions { BrowserIconSource = "  nope  " };
        options.Normalize();

        Assert.Equal("Website", options.BrowserIconSource);
    }
}
