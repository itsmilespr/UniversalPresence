using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

public class SelectBestTests
{
    private static MediaSnapshot Snap(PlaybackState status, bool current = false, DateTimeOffset? updated = null) =>
        new()
        {
            Status = status,
            IsCurrentSession = current,
            SourceUpdatedAt = updated ?? DateTimeOffset.MinValue,
            AppUserModelId = "aumid",
            Title = "title",
        };

    [Fact]
    public void PlayingBeatsPaused()
    {
        var sessions = new[]
        {
            Snap(PlaybackState.Paused),
            Snap(PlaybackState.Playing),
        };

        var best = SmtcMonitor.SelectBest(sessions);

        Assert.NotNull(best);
        Assert.Equal(PlaybackState.Playing, best!.Status);
    }

    [Fact]
    public void CurrentSessionWinsTie()
    {
        var sessions = new[]
        {
            Snap(PlaybackState.Playing, current: false),
            Snap(PlaybackState.Playing, current: true),
        };

        var best = SmtcMonitor.SelectBest(sessions);

        Assert.NotNull(best);
        Assert.True(best!.IsCurrentSession);
    }

    [Fact]
    public void MostRecentlyUpdatedWinsTie()
    {
        var now = DateTimeOffset.UtcNow;
        var sessions = new[]
        {
            Snap(PlaybackState.Playing, updated: now.AddMinutes(-1)),
            Snap(PlaybackState.Playing, updated: now),
        };

        var best = SmtcMonitor.SelectBest(sessions);

        Assert.NotNull(best);
        Assert.Equal(now, best!.SourceUpdatedAt);
    }

    [Fact]
    public void EmptyReturnsNull()
    {
        Assert.Null(SmtcMonitor.SelectBest(Array.Empty<MediaSnapshot>()));
    }

    [Fact]
    public void DeduplicatesTwoSessionsOfTheSamePlayer()
    {
        var stale = Snap(PlaybackState.Playing, updated: DateTimeOffset.UtcNow.AddMinutes(-1))
            with { AppUserModelId = "spotify", Title = "Old" };
        var fresh = Snap(PlaybackState.Playing, updated: DateTimeOffset.UtcNow)
            with { AppUserModelId = "spotify", Title = "New" };

        var deduped = SmtcMonitor.DeduplicatePerPlayer(new[] { stale, fresh });

        Assert.Single(deduped);
        Assert.Equal("New", deduped[0].Title);
    }

    [Fact]
    public void KeepsSessionsFromDifferentPlayers()
    {
        var first = Snap(PlaybackState.Playing) with { AppUserModelId = "a" };
        var second = Snap(PlaybackState.Playing) with { AppUserModelId = "b" };

        Assert.Equal(2, SmtcMonitor.DeduplicatePerPlayer(new[] { first, second }).Count);
    }

    [Fact]
    public void DetectsPodcastAppsOnly()
    {
        Assert.True(SmtcMonitor.IsPodcastPlayer("PocketCasts", "Pocket Casts", null));
        Assert.True(SmtcMonitor.IsPodcastPlayer("", "AntennaPod", "antennapod.exe"));
        Assert.False(SmtcMonitor.IsPodcastPlayer("SpotifyAB.SpotifyMusic", "Spotify", "Spotify.exe"));
    }
}
