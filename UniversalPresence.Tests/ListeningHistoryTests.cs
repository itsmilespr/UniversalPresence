using UniversalPresence.Infrastructure;
using Xunit;

namespace UniversalPresence.Tests;

/// <summary>
/// Persistencia y agregados del historial local (JSON Lines). Todo se escribe en una
/// carpeta temporal: nunca toca el historial real del usuario.
/// </summary>
public sealed class ListeningHistoryTests : IDisposable
{
    private readonly string _directory;
    private readonly string _path;

    public ListeningHistoryTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "up-history-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "history.jsonl");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void AppendAndReadRoundTrip()
    {
        var history = new ListeningHistoryService(90, 5000, _path);
        var at = new DateTimeOffset(2026, 3, 15, 10, 30, 0, TimeSpan.Zero);

        Assert.True(history.Record("Song A", "Artist A", "Album A", "Player", at, 180_000));
        Assert.True(history.Record("Song B", "Artist B", "", "Other", at.AddMinutes(4)));

        var entries = history.ReadAll();
        Assert.Equal(2, entries.Count);
        Assert.Equal("Song A", entries[0].Title);
        Assert.Equal("Artist A", entries[0].Artist);
        Assert.Equal("Album A", entries[0].Album);
        Assert.Equal("Player", entries[0].Player);
        Assert.Equal(180_000, entries[0].DurationMs);
        Assert.True(DateTimeOffset.TryParse(entries[0].At, out var parsed));
        Assert.Equal(at, parsed);
        Assert.Equal("Song B", entries[1].Title);
        Assert.Equal(0, entries[1].DurationMs);
    }

    [Fact]
    public void ReadsLegacyFormatAndSkipsCorruptLines()
    {
        File.WriteAllLines(_path, new[]
        {
            "{\"at\":\"2025-12-01T08:00:00.0000000+00:00\",\"title\":\"Legacy\",\"artist\":\"Old\",\"album\":\"\",\"player\":\"Player\",\"durationMs\":123000}",
            "{ broken line without closing",
            "",
            "{\"title\":\"Without date\",\"artist\":\"X\"}",
            "{\"at\":\"2025-12-02T09:00:00.0000000+00:00\",\"title\":\"Second\",\"artist\":\"New\",\"album\":\"A\",\"player\":\"Player2\",\"durationMs\":60000}",
        });

        var history = new ListeningHistoryService(90, 5000, _path);

        var entries = history.ReadAll();
        Assert.Equal(3, entries.Count);
        Assert.Equal("Legacy", entries[0].Title);
        Assert.Equal(123_000, entries[0].DurationMs);
        Assert.Equal("Without date", entries[1].Title);
        Assert.Equal("Second", entries[2].Title);
    }

    [Fact]
    public void ComputeAggregatesPlaysHoursArtistsAndTopLists()
    {
        var history = new ListeningHistoryService(90, 5000, _path);
        var now = DateTimeOffset.Now;

        history.Record("Song A", "Artist X", "Album", "Player", now, 60_000);
        history.Record("Song A", "Artist X", "Album", "Player", now, 60_000);
        history.Record("Song B", "Artist Y", "Album", "Player", now, 30_000);

        var stats = history.Compute(0);

        Assert.Equal(3, stats.Plays);
        Assert.Equal(150_000 / 3_600_000.0, stats.Hours, precision: 6);
        Assert.Equal(2, stats.Artists);
        Assert.Equal(2, stats.Tracks);
        Assert.Equal("Artist X", stats.TopArtists[0].Name);
        Assert.Equal(2, stats.TopArtists[0].Count);
        Assert.Equal("Song A — Artist X", stats.TopTracks[0].Name);
        Assert.Equal(2, stats.TopTracks[0].Count);
        Assert.Equal(7, stats.PerDay.Count);
        Assert.Equal(3, stats.PerDay[^1].Count);
    }

    [Fact]
    public void ComputeFiltersByDayRange()
    {
        var history = new ListeningHistoryService(90, 5000, _path);
        var now = DateTimeOffset.Now;

        history.Record("Recent", "Artist", "", "Player", now, 1000);
        history.Record("Old", "Artist", "", "Player", now.AddDays(-20), 1000);

        Assert.Equal(2, history.Compute(0).Plays);
        Assert.Equal(1, history.Compute(7).Plays);
        Assert.Equal(2, history.Compute(30).Plays);
    }

    [Fact]
    public void HistoryPersistsAcrossServiceInstances()
    {
        var first = new ListeningHistoryService(90, 5000, _path);
        first.Record("Persisted", "Artist", "Album", "Player", DateTimeOffset.Now, 42_000);

        var second = new ListeningHistoryService(90, 5000, _path);

        var entry = Assert.Single(second.ReadAll());
        Assert.Equal("Persisted", entry.Title);
        Assert.Equal(42_000, entry.DurationMs);
    }

    [Fact]
    public void RecordEscapesNewlinesAndQuotes()
    {
        var history = new ListeningHistoryService(90, 5000, _path);

        Assert.True(history.Record("Line \"quoted\"\nnext", "Artist", "", "Player", DateTimeOffset.Now));

        var rawLines = File.ReadAllLines(_path);
        var entry = Assert.Single(history.ReadAll());
        Assert.Single(rawLines);
        Assert.Equal("Line \"quoted\"\nnext", entry.Title);
    }

    [Fact]
    public void RecordFailureReturnsFalseAndLogsWithoutSensitivePaths()
    {
        var logLines = new List<string>();
        using var log = Log.ForTesting(logLines.Add);
        var history = new ListeningHistoryService(90, 5000, _path, log);

        using (new FileStream(_path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var ok = history.Record("Blocked", "Artist", "", "Player", DateTimeOffset.Now);
            Assert.False(ok);
        }

        var warning = Assert.Single(logLines);
        Assert.Contains("No se pudo guardar una escucha", warning);
        Assert.DoesNotContain(_path, warning);
        Assert.DoesNotContain(_directory, warning);

        // Cuando el archivo se libera, el servicio se recupera sin recrear nada.
        Assert.True(history.Record("Recovered", "Artist", "", "Player", DateTimeOffset.Now));
        Assert.Equal("Recovered", Assert.Single(history.ReadAll()).Title);
    }

    [Fact]
    public void RepeatedWriteFailuresAreThrottledInTheLog()
    {
        var logLines = new List<string>();
        using var log = Log.ForTesting(logLines.Add);
        // La ruta es una carpeta: todas las escrituras fallan.
        var history = new ListeningHistoryService(90, 5000, _directory, log);

        for (var index = 0; index < 5; index++)
        {
            Assert.False(history.Record($"Song {index}", "Artist", "", "Player", DateTimeOffset.Now));
        }

        Assert.Single(logLines);
        Assert.Contains("No se pudo guardar una escucha", logLines[0]);
        Assert.DoesNotContain(_directory, logLines[0]);
    }

    [Fact]
    public void MissingDirectoryIsCreatedOnRecord()
    {
        var nested = Path.Combine(_directory, "nested", "deeper");
        var path = Path.Combine(nested, "history.jsonl");
        var history = new ListeningHistoryService(90, 5000, path);

        Assert.True(history.Record("Song", "Artist", "", "Player", DateTimeOffset.Now));

        Assert.True(File.Exists(path));
        Assert.Single(history.ReadAll());
    }

    [Fact]
    public void RecordedLineKeepsTheExistingJsonShape()
    {
        var history = new ListeningHistoryService(90, 5000, _path);
        history.Record("Song", "Artist", "Album", "Player", DateTimeOffset.Now, 1000);

        var line = Assert.Single(File.ReadAllLines(_path));
        using var document = System.Text.Json.JsonDocument.Parse(line);
        var root = document.RootElement;

        Assert.Equal(6, root.EnumerateObject().Count());
        foreach (var name in new[] { "at", "title", "artist", "album", "player", "durationMs" })
        {
            Assert.True(root.TryGetProperty(name, out _), $"Falta la propiedad {name}.");
        }
    }
}
