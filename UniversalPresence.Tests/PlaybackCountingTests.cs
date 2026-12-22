using UniversalPresence.Configuration;
using UniversalPresence.Core;
using UniversalPresence.Infrastructure;
using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

/// <summary>
/// Cobertura del conteo de reproducciones consecutivas (×N) y del registro en historial.
/// Usa almacenamiento temporal y tiempo inyectado: no depende del reloj real ni escribe en
/// el historial del usuario.
/// </summary>
public sealed class PlaybackCountingTests : IDisposable
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan SongDuration = TimeSpan.FromSeconds(240);

    private readonly string _directory;
    private readonly string _historyPath;
    private readonly List<string> _logLines = new();
    private readonly Log _log;

    public PlaybackCountingTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "up-count-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _historyPath = Path.Combine(_directory, "history.jsonl");
        _log = Log.ForTesting(line =>
        {
            lock (_logLines)
            {
                _logLines.Add(line);
            }
        });
    }

    public void Dispose()
    {
        _log.Dispose();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    // ---------- UpdatePlayCount ----------

    [Fact]
    public void NewSongStartsCounterAtOne()
    {
        var engine = NewEngine();
        var current = Snapshot(position: TimeSpan.Zero);

        engine.UpdatePlayCount(null, current, seeked: false, BaseTime);

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void SameSongContinuingKeepsCounter()
    {
        var engine = NewEngine();
        var first = Snapshot(position: TimeSpan.Zero);
        var later = Snapshot(position: TimeSpan.FromSeconds(45));

        engine.UpdatePlayCount(first, later, seeked: false, BaseTime.AddSeconds(45));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void RepeatAfterReachingTheEndIncrementsOnce()
    {
        var engine = NewEngine();
        var ended = Snapshot(position: SongDuration - TimeSpan.FromMilliseconds(400));

        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(200));
        engine.UpdatePlayCount(ended, restarted, seeked: true, BaseTime);
        Assert.Equal(1, engine.PlayCount);

        var next = Snapshot(position: TimeSpan.FromMilliseconds(1200));
        engine.UpdatePlayCount(restarted, next, seeked: false, BaseTime.AddSeconds(1));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RepeatBeforeTheLastSecondIncrements()
    {
        var engine = NewEngine();
        var ended = Snapshot(position: SongDuration - TimeSpan.FromMilliseconds(800));
        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(100));

        engine.UpdatePlayCount(ended, restarted, seeked: true, BaseTime);
        engine.UpdatePlayCount(
            restarted,
            Snapshot(position: TimeSpan.FromMilliseconds(1100)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RepeatWithMoreThanFiveSecondsRemainingIsDetected()
    {
        var engine = NewEngine();
        // Quedan 8 segundos para el final (más de los 5 s que exigía la condición anterior).
        var previous = Snapshot(
            position: SongDuration - TimeSpan.FromSeconds(8),
            capturedAt: BaseTime);
        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(200), capturedAt: BaseTime);

        engine.UpdatePlayCount(previous, restarted, seeked: true, BaseTime);
        engine.UpdatePlayCount(
            restarted,
            Snapshot(position: TimeSpan.FromMilliseconds(1200)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RepeatAfterAStaleReadingProjectsTheTrackEnd()
    {
        var engine = NewEngine();
        // La lectura anterior es de hace 30 s: con 20 s restantes, la pista ya terminó.
        var stale = Snapshot(
            position: TimeSpan.FromSeconds(180),
            duration: TimeSpan.FromSeconds(200),
            capturedAt: BaseTime.AddSeconds(-30));
        var restarted = Snapshot(
            position: TimeSpan.FromMilliseconds(200),
            duration: TimeSpan.FromSeconds(200),
            capturedAt: BaseTime);

        engine.UpdatePlayCount(stale, restarted, seeked: true, BaseTime);
        engine.UpdatePlayCount(
            restarted,
            Snapshot(
                position: TimeSpan.FromMilliseconds(1200),
                duration: TimeSpan.FromSeconds(200)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RepeatIsDetectedWhenThePlayerStopsAtTheEndWithPositionReset()
    {
        var engine = NewEngine();
        // Muchos reproductores pasan por Stopped al terminar la pista y reinician la
        // posición a 0. Ese parpadeo no debe borrar la repetición ni el contador.
        var early = Snapshot(position: TimeSpan.FromSeconds(30), capturedAt: BaseTime.AddSeconds(-200));
        engine.UpdatePlayCount(null, early, seeked: false, BaseTime.AddSeconds(-200));

        var playingNearEnd = Snapshot(
            position: SongDuration - TimeSpan.FromMilliseconds(400),
            capturedAt: BaseTime);
        engine.UpdatePlayCount(early, playingNearEnd, seeked: false, BaseTime);

        var stoppedAtZero = Snapshot(
            position: TimeSpan.Zero,
            status: PlaybackState.Stopped,
            capturedAt: BaseTime.AddSeconds(1));
        var restarted = Snapshot(
            position: TimeSpan.FromMilliseconds(200),
            capturedAt: BaseTime.AddSeconds(2));

        engine.UpdatePlayCount(playingNearEnd, stoppedAtZero, seeked: false, BaseTime.AddSeconds(1));
        engine.UpdatePlayCount(stoppedAtZero, restarted, seeked: false, BaseTime.AddSeconds(2));
        engine.UpdatePlayCount(
            restarted,
            Snapshot(position: TimeSpan.FromMilliseconds(1200), capturedAt: BaseTime.AddSeconds(3)),
            seeked: false,
            BaseTime.AddSeconds(3));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RestartFromAnIntermediatePositionCountsWithoutAManualSeek()
    {
        var engine = NewEngine();
        var previous = Snapshot(position: TimeSpan.FromSeconds(90));
        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(200));

        engine.UpdatePlayCount(previous, restarted, seeked: false, BaseTime);
        engine.UpdatePlayCount(
            restarted,
            Snapshot(position: TimeSpan.FromMilliseconds(1200)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void ManualSeekToTheStartMidTrackDoesNotCount()
    {
        var engine = NewEngine();
        var previous = Snapshot(position: TimeSpan.FromSeconds(90), capturedAt: BaseTime);
        var seekedToStart = Snapshot(position: TimeSpan.FromMilliseconds(200), capturedAt: BaseTime);

        engine.UpdatePlayCount(previous, seekedToStart, seeked: true, BaseTime);
        engine.UpdatePlayCount(
            seekedToStart,
            Snapshot(position: TimeSpan.FromMilliseconds(1200)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void SeekBackToAnEarlierSectionDoesNotCount()
    {
        var engine = NewEngine();
        var previous = Snapshot(position: TimeSpan.FromSeconds(120));
        var seekedBack = Snapshot(position: TimeSpan.FromSeconds(40));

        engine.UpdatePlayCount(previous, seekedBack, seeked: true, BaseTime);
        engine.UpdatePlayCount(
            seekedBack,
            Snapshot(position: TimeSpan.FromSeconds(41)),
            seeked: false,
            BaseTime.AddSeconds(1));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void PauseAndResumeDoNotCount()
    {
        var engine = NewEngine();
        var playing = Snapshot(position: TimeSpan.FromSeconds(60));
        var paused = Snapshot(position: TimeSpan.FromSeconds(60), status: PlaybackState.Paused);
        var resumed = Snapshot(position: TimeSpan.FromSeconds(60));

        engine.UpdatePlayCount(playing, paused, seeked: false, BaseTime);
        engine.UpdatePlayCount(paused, resumed, seeked: false, BaseTime.AddSeconds(5));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void PauseAndResumeAtTheStartDoNotCount()
    {
        var engine = NewEngine();
        var playing = Snapshot(position: TimeSpan.FromSeconds(2));
        var paused = Snapshot(position: TimeSpan.FromSeconds(2), status: PlaybackState.Paused);
        var resumed = Snapshot(position: TimeSpan.FromSeconds(2));

        engine.UpdatePlayCount(playing, paused, seeked: false, BaseTime);
        engine.UpdatePlayCount(paused, resumed, seeked: false, BaseTime.AddSeconds(1));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void PlayerChangeResetsTheCounter()
    {
        var engine = NewEngine();
        ConfirmOneRepeat(engine);
        Assert.Equal(2, engine.PlayCount);

        var otherPlayer = Snapshot(position: TimeSpan.Zero, aumid: "other.player", player: "Other");
        engine.UpdatePlayCount(Snapshot(position: TimeSpan.FromSeconds(30)), otherPlayer, false, BaseTime.AddSeconds(10));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void SmallDurationChangeKeepsTheCounter()
    {
        var engine = NewEngine();
        var confirmed = ConfirmOneRepeat(engine);

        engine.UpdatePlayCount(
            confirmed,
            Snapshot(position: TimeSpan.FromSeconds(30), duration: SongDuration + TimeSpan.FromSeconds(2)),
            seeked: false,
            BaseTime.AddSeconds(2));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void CapitalizationAndWhitespaceChangesKeepTheCounter()
    {
        var engine = NewEngine();
        var confirmed = ConfirmOneRepeat(engine);

        engine.UpdatePlayCount(
            confirmed,
            Snapshot(
                title: "  SONG  ",
                artist: "ARTIST",
                album: "album",
                position: TimeSpan.FromSeconds(30)),
            seeked: false,
            BaseTime.AddSeconds(2));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void MetadataEnrichmentKeepsTheCounter()
    {
        var engine = NewEngine();
        var bare = Snapshot(title: "Song", artist: "", album: "", position: TimeSpan.FromSeconds(60));
        var enriched = Snapshot(title: "Song", artist: "Artist", album: "Album", position: TimeSpan.FromSeconds(61));

        engine.UpdatePlayCount(bare, enriched, seeked: false, BaseTime);

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void DifferentSongsStillResetTheCounter()
    {
        var engine = NewEngine();
        var confirmed = ConfirmOneRepeat(engine);
        Assert.Equal(2, engine.PlayCount);

        engine.UpdatePlayCount(
            confirmed,
            Snapshot(title: "Other Song", position: TimeSpan.Zero),
            seeked: false,
            BaseTime.AddSeconds(2));
        Assert.Equal(1, engine.PlayCount);

        ConfirmOneRepeat(engine);
        engine.UpdatePlayCount(
            confirmed,
            Snapshot(title: "Song", artist: "Other Artist", position: TimeSpan.Zero),
            seeked: false,
            BaseTime.AddSeconds(4));
        Assert.Equal(1, engine.PlayCount);

        ConfirmOneRepeat(engine);
        engine.UpdatePlayCount(
            confirmed,
            Snapshot(position: TimeSpan.Zero, duration: SongDuration + TimeSpan.FromSeconds(30)),
            seeked: false,
            BaseTime.AddSeconds(6));
        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void IncompleteMetadataDoesNotResetTheCounter()
    {
        var engine = NewEngine();
        var confirmed = ConfirmOneRepeat(engine);

        var empty = Snapshot(title: "", artist: "", position: TimeSpan.FromSeconds(5));
        engine.UpdatePlayCount(confirmed, empty, seeked: false, BaseTime.AddSeconds(2));
        Assert.Equal(2, engine.PlayCount);

        var restored = Snapshot(position: TimeSpan.FromSeconds(6));
        engine.UpdatePlayCount(empty, restored, seeked: false, BaseTime.AddSeconds(3));
        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void DuplicateSnapshotsAfterRepeatDoNotIncrementAgain()
    {
        var engine = NewEngine();
        var ended = Snapshot(position: SongDuration - TimeSpan.FromMilliseconds(300));
        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(200));

        engine.UpdatePlayCount(ended, restarted, seeked: true, BaseTime);
        engine.UpdatePlayCount(restarted, Snapshot(position: TimeSpan.FromMilliseconds(200)), false, BaseTime.AddMilliseconds(300));
        engine.UpdatePlayCount(restarted, Snapshot(position: TimeSpan.FromMilliseconds(200)), false, BaseTime.AddMilliseconds(500));
        engine.UpdatePlayCount(restarted, Snapshot(position: TimeSpan.FromMilliseconds(1200)), false, BaseTime.AddSeconds(1));
        Assert.Equal(2, engine.PlayCount);

        var advanced = Snapshot(position: TimeSpan.FromMilliseconds(1200));
        engine.UpdatePlayCount(advanced, Snapshot(position: TimeSpan.FromMilliseconds(200)), false, BaseTime.AddSeconds(2));
        engine.UpdatePlayCount(advanced, Snapshot(position: TimeSpan.FromMilliseconds(1200)), false, BaseTime.AddSeconds(3));

        Assert.Equal(2, engine.PlayCount);
    }

    [Fact]
    public void RapidPositionChangesDoNotCreateFalsePlays()
    {
        var engine = NewEngine();
        var previous = Snapshot(position: TimeSpan.FromSeconds(60));
        var first = Snapshot(position: TimeSpan.FromMilliseconds(200));

        engine.UpdatePlayCount(previous, first, seeked: false, BaseTime);
        engine.UpdatePlayCount(first, Snapshot(position: TimeSpan.FromSeconds(30)), false, BaseTime.AddMilliseconds(900));
        engine.UpdatePlayCount(Snapshot(position: TimeSpan.FromSeconds(30)), Snapshot(position: TimeSpan.FromSeconds(40)), false, BaseTime.AddSeconds(1));
        engine.UpdatePlayCount(Snapshot(position: TimeSpan.FromSeconds(40)), Snapshot(position: TimeSpan.FromSeconds(50)), false, BaseTime.AddSeconds(1.5));

        Assert.Equal(1, engine.PlayCount);
    }

    [Fact]
    public void TransientMetadataGapHoldsPresenceForOneSecond()
    {
        var engine = NewEngine();
        var previous = Snapshot(title: "Old Song", artist: "Old Artist");
        var empty = Snapshot(title: "", artist: "");

        Assert.True(engine.IsTransientMetadataGap(empty, previous, BaseTime));
        Assert.True(engine.IsTransientMetadataGap(empty, previous, BaseTime.AddMilliseconds(900)));
        Assert.False(engine.IsTransientMetadataGap(empty, previous, BaseTime.AddMilliseconds(1100)));
    }

    [Fact]
    public void MetadataGapDoesNotTriggerForAnotherPlayerOrCompleteMetadata()
    {
        var engine = NewEngine();
        var previous = Snapshot(title: "Old Song", artist: "Old Artist");
        var otherPlayerEmpty = Snapshot(title: "", artist: "", aumid: "other.player", player: "Other");

        Assert.False(engine.IsTransientMetadataGap(otherPlayerEmpty, previous, BaseTime));
        Assert.False(engine.IsTransientMetadataGap(Snapshot(title: "New"), previous, BaseTime));
    }

    // ---------- RecordListening ----------

    [Fact]
    public void RecordListeningRegistersANormalPlay()
    {
        var engine = NewEngine();
        var snapshot = Snapshot(title: "Song A", artist: "Artist A", album: "Album A", duration: TimeSpan.FromSeconds(180));

        engine.RecordListening(snapshot);

        var entry = Assert.Single(ReadHistory(_historyPath));
        Assert.Equal("Song A", entry.Title);
        Assert.Equal("Artist A", entry.Artist);
        Assert.Equal("Album A", entry.Album);
        Assert.Equal("Player", entry.Player);
        Assert.Equal(180_000, entry.DurationMs);
    }

    [Fact]
    public void RecordListeningDoesNotDuplicatePauseAndResume()
    {
        var engine = NewEngine();
        var playing = Snapshot(title: "Song A", artist: "Artist A");

        engine.RecordListening(playing);
        engine.RecordListening(playing with { Status = PlaybackState.Paused });
        engine.RecordListening(playing);

        Assert.Single(ReadHistory(_historyPath));
    }

    [Fact]
    public void RecordListeningRegistersASongChange()
    {
        var engine = NewEngine();

        engine.RecordListening(Snapshot(title: "Song A", artist: "Artist A"));
        engine.RecordListening(Snapshot(title: "Song B", artist: "Artist A"));

        var entries = ReadHistory(_historyPath);
        Assert.Equal(2, entries.Count);
        Assert.Equal("Song A", entries[0].Title);
        Assert.Equal("Song B", entries[1].Title);
    }

    [Fact]
    public void RecordListeningRegistersAConfirmedRepeat()
    {
        var engine = NewEngine();

        engine.RecordListening(Snapshot(title: "Song A", artist: "Artist A", playCount: 1));
        engine.RecordListening(Snapshot(title: "Song A", artist: "Artist A", playCount: 2));

        Assert.Equal(2, ReadHistory(_historyPath).Count);
    }

    [Fact]
    public void RecordListeningWorksWhenDiscordCannotCreateAnActivity()
    {
        var options = new AppOptions { Language = "en", ListeningHistory = true, HideIfNoArtwork = true };
        var engine = NewEngine(options);
        var snapshot = Snapshot(title: "No Cover", artist: "Artist");

        // Con HideIfNoArtwork y sin portada, ActivityFactory devuelve null.
        var activity = new ActivityFactory(options).Create(snapshot);
        Assert.Null(activity);

        engine.RecordListening(snapshot);

        var entry = Assert.Single(ReadHistory(_historyPath));
        Assert.Equal("No Cover", entry.Title);
    }

    [Fact]
    public void RecordListeningWorksWithoutArtworkOrDiscordConfiguration()
    {
        var options = new AppOptions
        {
            Language = "en",
            ListeningHistory = true,
            DiscordClientId = "",
        };
        var engine = NewEngine(options);
        var snapshot = Snapshot(title: "Offline Song", artist: "Artist");

        engine.RecordListening(snapshot);

        var entry = Assert.Single(ReadHistory(_historyPath));
        Assert.Equal("Offline Song", entry.Title);
    }

    [Fact]
    public void RecordListeningRespectsTheHistorySetting()
    {
        var options = new AppOptions { Language = "en", ListeningHistory = false };
        var engine = NewEngine(options);

        engine.RecordListening(Snapshot(title: "Song A", artist: "Artist A"));

        Assert.Empty(ReadHistory(_historyPath));
    }

    [Fact]
    public void RecordListeningSkipsEmptyMetadataAndRecoversWhenItCompletes()
    {
        var engine = NewEngine();
        var empty = Snapshot(title: "", artist: "", position: TimeSpan.FromSeconds(1));
        var complete = Snapshot(title: "Late Song", artist: "Late Artist", position: TimeSpan.FromSeconds(2));

        engine.RecordListening(empty);
        Assert.Empty(ReadHistory(_historyPath));

        engine.RecordListening(complete);
        Assert.Single(ReadHistory(_historyPath));

        engine.RecordListening(complete);
        Assert.Single(ReadHistory(_historyPath));
    }

    [Fact]
    public void RecordListeningRecoversMetadataThatArrivesWhilePaused()
    {
        var engine = NewEngine();
        engine.RecordListening(Snapshot(title: "", artist: "", position: TimeSpan.FromSeconds(1)));

        engine.RecordListening(Snapshot(
            title: "Paused Song",
            artist: "Artist",
            position: TimeSpan.FromSeconds(2),
            status: PlaybackState.Paused));

        var entry = Assert.Single(ReadHistory(_historyPath));
        Assert.Equal("Paused Song", entry.Title);
    }

    [Fact]
    public void RecordListeningKeepsPartialMetadata()
    {
        var engine = NewEngine();

        engine.RecordListening(Snapshot(title: "Only Title", artist: ""));

        var entry = Assert.Single(ReadHistory(_historyPath));
        Assert.Equal("Only Title", entry.Title);
        Assert.Equal("", entry.Artist);
    }

    [Fact]
    public void RecordListeningDoesNotDuplicateWhenMetadataIsEnriched()
    {
        var engine = NewEngine();

        engine.RecordListening(Snapshot(title: "Song", artist: "", album: ""));
        engine.RecordListening(Snapshot(title: "Song", artist: "Artist", album: "Album"));

        Assert.Single(ReadHistory(_historyPath));
    }

    [Fact]
    public void RecordListeningLogsWriteFailuresOnceWithoutStoppingPlayback()
    {
        // La ruta es una carpeta: File.AppendAllText falla siempre.
        var failingHistory = new ListeningHistoryService(90, 1000, _directory, _log);
        var engine = NewEngine(new AppOptions { Language = "en", ListeningHistory = true }, failingHistory);

        engine.RecordListening(Snapshot(title: "Song A", artist: "Artist"));
        engine.RecordListening(Snapshot(title: "Song B", artist: "Artist"));
        engine.RecordListening(Snapshot(title: "Song C", artist: "Artist"));

        // Sigue operativo: un cambio de canción posterior no lanza.
        engine.RecordListening(Snapshot(title: "Song D", artist: "Artist"));

        lock (_logLines)
        {
            var warnings = _logLines.Where(line => line.Contains("historial", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Single(warnings);
            Assert.Contains("No se pudo guardar una escucha", warnings[0]);
            Assert.DoesNotContain(_directory, warnings[0]);
        }
    }

    // ---------- Helpers ----------

    /// <summary>Deja el contador en 2 tras una repetición confirmada y devuelve la lectura final.</summary>
    private static MediaSnapshot ConfirmOneRepeat(PresenceEngine engine)
    {
        var ended = Snapshot(position: SongDuration - TimeSpan.FromMilliseconds(300));
        var restarted = Snapshot(position: TimeSpan.FromMilliseconds(200));
        engine.UpdatePlayCount(ended, restarted, seeked: true, BaseTime);
        var next = Snapshot(position: TimeSpan.FromMilliseconds(1200));
        engine.UpdatePlayCount(restarted, next, seeked: false, BaseTime.AddSeconds(1));
        return next;
    }

    private PresenceEngine NewEngine(AppOptions? options = null)
    {
        var opts = options ?? new AppOptions { Language = "en", ListeningHistory = true };
        var history = new ListeningHistoryService(90, 1000, _historyPath, _log);
        return new PresenceEngine(opts, _log, history);
    }

    private PresenceEngine NewEngine(AppOptions options, ListeningHistoryService history)
    {
        return new PresenceEngine(options, _log, history);
    }

    private static IReadOnlyList<ListeningHistoryService.HistoryEntry> ReadHistory(string path)
    {
        return new ListeningHistoryService(90, 1000, path).ReadAll();
    }

    private static MediaSnapshot Snapshot(
        string title = "Song",
        string artist = "Artist",
        string album = "Album",
        TimeSpan? position = null,
        TimeSpan? duration = null,
        PlaybackState status = PlaybackState.Playing,
        string aumid = "player.app",
        string player = "Player",
        int playCount = 1,
        DateTimeOffset? capturedAt = null)
    {
        return new MediaSnapshot
        {
            AppUserModelId = aumid,
            PlayerName = player,
            Title = title,
            Artist = artist,
            Album = album,
            Position = position ?? TimeSpan.Zero,
            Duration = duration ?? SongDuration,
            Status = status,
            PlayCount = playCount,
            CapturedAt = capturedAt ?? BaseTime,
        };
    }
}
