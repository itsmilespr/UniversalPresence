using UniversalPresence.Configuration;
using UniversalPresence.Core;
using UniversalPresence.Diagnostics;
using UniversalPresence.Discord;
using UniversalPresence.Infrastructure;
using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

/// <summary>
/// Pruebas deterministas del recorrido completo de ×N: conteo confirmado → snapshot con
/// PlayCount actualizado → actividad con sufijo ×N → clave distinta → nueva petición de
/// publicación → publicador simulado. No usa red, Discord real ni el reloj de pared.
/// </summary>
public sealed class PlayCountPublishTests : IDisposable
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan SongDuration = TimeSpan.FromSeconds(240);

    private readonly string _directory;
    private readonly string _historyPath;
    private readonly List<string> _logLines = new();
    private readonly Log _log;

    public PlayCountPublishTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "up-publish-tests-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public async Task FirstPlayPublishesActivityWithoutCounter()
    {
        var options = Options();
        var factory = new ActivityFactory(options);
        var recorder = new PublishRecorder();
        var engine = NewEngine(options, recorder);

        using var cts = new CancellationTokenSource();
        var loop = engine.PublishLoopAsync(cts.Token);
        try
        {
            var play1 = Snapshot(TimeSpan.FromSeconds(30));
            var activity1 = factory.Create(play1);
            var textKey1 = PresenceEngine.ActivityTextKey(play1, activity1);
            var key1 = PresenceEngine.ActivityPublishKey(play1, activity1);

            engine.RequestPublish(
                activity1,
                key1,
                PublishPriority.Content,
                play1.Position,
                play1.CapturedAt,
                PresenceEngine.TrackKey(play1),
                textKey1);

            await recorder.WaitForCallsAsync(1);

            var published = Assert.Single(recorder.Calls);
            Assert.NotNull(published);
            Assert.Equal("Integration Song", published!.Details);
            Assert.DoesNotContain("×", published.State ?? "");
            Assert.Equal(key1, engine.DesiredKey);
        }
        finally
        {
            cts.Cancel();
            await loop;
        }
    }

    [Fact]
    public async Task ConfirmedRepeatsPublishTimesTwoAndTimesThree()
    {
        var options = Options();
        var factory = new ActivityFactory(options);
        var recorder = new PublishRecorder();
        var engine = NewEngine(options, recorder);

        using var cts = new CancellationTokenSource();
        var loop = engine.PublishLoopAsync(cts.Token);
        try
        {
            // Primera reproducción.
            var play1 = Snapshot(TimeSpan.FromSeconds(30));
            var activity1 = factory.Create(play1);
            var textKey1 = PresenceEngine.ActivityTextKey(play1, activity1);
            var key1 = PresenceEngine.ActivityPublishKey(play1, activity1);

            engine.RequestPublish(
                activity1, key1, PublishPriority.Content,
                play1.Position, play1.CapturedAt, PresenceEngine.TrackKey(play1), textKey1);
            await recorder.WaitForCallsAsync(1);
            Assert.Equal(key1, engine.DesiredKey);

            // Primera repetición: el motor confirma PlayCount = 2.
            var confirmed1 = ConfirmRepeat(engine, BaseTime);
            Assert.Equal(2, engine.PlayCount);

            var input2 = PresenceEngine.ApplyPlayCount(confirmed1, engine.PlayCount);
            Assert.NotNull(input2);
            Assert.Equal(2, input2!.PlayCount);

            var activity2 = factory.Create(input2);
            Assert.NotNull(activity2);
            Assert.Contains("×2", activity2!.State);

            var textKey2 = PresenceEngine.ActivityTextKey(input2, activity2);
            var key2 = PresenceEngine.ActivityPublishKey(input2, activity2);

            // El cambio exclusivo de PlayCount cambia textKey y clave final, y la
            // deduplicación no lo descarta.
            Assert.NotEqual(textKey1, textKey2);
            Assert.NotEqual(key1, key2);
            Assert.NotEqual(engine.DesiredKey, key2);
            Assert.True(engine.NeedsPublish(key2, forceRepublish: false, driftResync: false));

            engine.RequestPublish(
                activity2, key2, PublishPriority.Content,
                input2.Position, input2.CapturedAt, PresenceEngine.TrackKey(input2), textKey2);
            await recorder.WaitForCallsAsync(2);

            Assert.Equal(2, recorder.Calls.Count);
            Assert.Contains("×2", recorder.Calls[1]!.State);
            Assert.Equal(PublishPriority.Content, recorder.Priorities[1]);

            // La misma actividad otra vez no pide un envío redundante.
            Assert.Equal(key2, engine.DesiredKey);
            Assert.False(engine.NeedsPublish(key2, forceRepublish: false, driftResync: false));
            Assert.Equal(2, recorder.Calls.Count);

            // Segunda repetición: PlayCount = 3 → nueva actividad y nueva publicación.
            var confirmed2 = ConfirmRepeat(engine, BaseTime.AddSeconds(120));
            Assert.Equal(3, engine.PlayCount);

            var input3 = PresenceEngine.ApplyPlayCount(confirmed2, engine.PlayCount);
            Assert.NotNull(input3);
            Assert.Equal(3, input3!.PlayCount);

            var activity3 = factory.Create(input3);
            Assert.NotNull(activity3);
            Assert.Contains("×3", activity3!.State);

            var textKey3 = PresenceEngine.ActivityTextKey(input3, activity3);
            var key3 = PresenceEngine.ActivityPublishKey(input3, activity3);

            Assert.NotEqual(textKey2, textKey3);
            Assert.NotEqual(key2, key3);
            Assert.True(engine.NeedsPublish(key3, forceRepublish: false, driftResync: false));

            engine.RequestPublish(
                activity3, key3, PublishPriority.Content,
                input3.Position, input3.CapturedAt, PresenceEngine.TrackKey(input3), textKey3);
            await recorder.WaitForCallsAsync(3);

            Assert.Equal(3, recorder.Calls.Count);
            Assert.Contains("×3", recorder.Calls[2]!.State);
            Assert.Equal(PublishPriority.Content, recorder.Priorities[2]);
            Assert.Equal(key3, engine.DesiredKey);
            Assert.False(engine.NeedsPublish(key3, forceRepublish: false, driftResync: false));
        }
        finally
        {
            cts.Cancel();
            await loop;
        }
    }

    [Fact]
    public void IdenticalSnapshotsShareTheSameKeys()
    {
        var options = Options();
        var factory = new ActivityFactory(options);
        var a = Snapshot(TimeSpan.FromSeconds(10));
        var b = Snapshot(TimeSpan.FromSeconds(10));

        var activityA = factory.Create(a);
        var activityB = factory.Create(b);

        Assert.Equal(
            PresenceEngine.ActivityTextKey(a, activityA),
            PresenceEngine.ActivityTextKey(b, activityB));
        Assert.Equal(
            PresenceEngine.ActivityPublishKey(a, activityA),
            PresenceEngine.ActivityPublishKey(b, activityB));
    }

    [Fact]
    public async Task DiagnosticsAreDisabledByDefault()
    {
        Assert.False(PlayCountDiag.IsEnabled);

        var options = Options();
        var factory = new ActivityFactory(options);
        var recorder = new PublishRecorder();
        var engine = NewEngine(options, recorder, playCountDiag: null);

        using var cts = new CancellationTokenSource();
        var loop = engine.PublishLoopAsync(cts.Token);
        try
        {
            ConfirmRepeat(engine, BaseTime);
            var input = PresenceEngine.ApplyPlayCount(
                Snapshot(TimeSpan.FromSeconds(2), playCount: engine.PlayCount), engine.PlayCount)!;
            var activity = factory.Create(input)!;
            var key = PresenceEngine.ActivityPublishKey(input, activity);
            var textKey = PresenceEngine.ActivityTextKey(input, activity);

            engine.RequestPublish(
                activity, key, PublishPriority.Content,
                input.Position, input.CapturedAt, PresenceEngine.TrackKey(input), textKey);
            await recorder.WaitForCallsAsync(1);

            lock (_logLines)
            {
                Assert.DoesNotContain(_logLines, line => line.Contains("[PLAYCOUNT]", StringComparison.Ordinal));
            }
        }
        finally
        {
            cts.Cancel();
            await loop;
        }
    }

    [Fact]
    public async Task DiagnosticsAreEmittedWhenEnabledAndHidePrivateData()
    {
        var options = Options();
        var factory = new ActivityFactory(options);
        var recorder = new PublishRecorder();
        var engine = NewEngine(options, recorder, playCountDiag: true);

        using var cts = new CancellationTokenSource();
        var loop = engine.PublishLoopAsync(cts.Token);
        try
        {
            ConfirmRepeat(engine, BaseTime);
            var input = PresenceEngine.ApplyPlayCount(
                Snapshot(TimeSpan.FromSeconds(2), playCount: engine.PlayCount), engine.PlayCount)!;
            var activity = factory.Create(input)!;
            var key = PresenceEngine.ActivityPublishKey(input, activity);
            var textKey = PresenceEngine.ActivityTextKey(input, activity);

            engine.RequestPublish(
                activity, key, PublishPriority.Content,
                input.Position, input.CapturedAt, PresenceEngine.TrackKey(input), textKey);
            await recorder.WaitForCallsAsync(1);

            List<string> diag;
            lock (_logLines)
            {
                diag = _logLines
                    .Where(line => line.Contains("[PLAYCOUNT]", StringComparison.Ordinal))
                    .ToList();
            }

            Assert.NotEmpty(diag);
            Assert.Contains(diag, line => line.Contains("startedover result=True", StringComparison.Ordinal));
            Assert.Contains(diag, line => line.Contains("candidate.created", StringComparison.Ordinal));
            Assert.Contains(diag, line => line.Contains("candidate.confirmed", StringComparison.Ordinal));
            Assert.Contains(diag, line => line.Contains("publish.requested", StringComparison.Ordinal));
            Assert.Contains(diag, line => line.Contains("publish.result", StringComparison.Ordinal));
            Assert.Contains(diag, line => line.Contains("accepted-by-service", StringComparison.Ordinal));

            // Privacidad: los diagnósticos no incluyen título, artista, álbum ni URLs.
            foreach (var line in diag)
            {
                Assert.DoesNotContain("Integration Song", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Integration Artist", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Integration Album", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("http", line, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            cts.Cancel();
            await loop;
        }
    }

    // ---------- Helpers ----------

    private static AppOptions Options() => new() { Language = "en", ListeningHistory = false };

    private PresenceEngine NewEngine(AppOptions options, PublishRecorder recorder, bool? playCountDiag = null)
    {
        var history = new ListeningHistoryService(90, 1000, _historyPath, _log);
        return new PresenceEngine(options, _log, history, playCountDiag, recorder.Publisher);
    }

    /// <summary>Simula la pista llegando al final y reiniciándose; devuelve la lectura confirmada.</summary>
    private static MediaSnapshot ConfirmRepeat(PresenceEngine engine, DateTimeOffset start)
    {
        var ended = Snapshot(SongDuration - TimeSpan.FromMilliseconds(300), capturedAt: start);
        var restarted = Snapshot(TimeSpan.FromMilliseconds(200), capturedAt: start);
        engine.UpdatePlayCount(ended, restarted, seeked: true, start);

        var confirmed = Snapshot(TimeSpan.FromMilliseconds(1200), capturedAt: start.AddSeconds(1));
        engine.UpdatePlayCount(restarted, confirmed, seeked: false, start.AddSeconds(1));
        return confirmed;
    }

    private static MediaSnapshot Snapshot(
        TimeSpan position,
        TimeSpan? duration = null,
        PlaybackState status = PlaybackState.Playing,
        DateTimeOffset? capturedAt = null,
        int playCount = 1)
    {
        return new MediaSnapshot
        {
            AppUserModelId = "player.app",
            PlayerName = "Player",
            Title = "Integration Song",
            Artist = "Integration Artist",
            Album = "Integration Album",
            Position = position,
            Duration = duration ?? SongDuration,
            Status = status,
            PlayCount = playCount,
            CapturedAt = capturedAt ?? BaseTime,
        };
    }

    /// <summary>Publicador simulado: registra cada envío y despierta a quien espera.</summary>
    private sealed class PublishRecorder
    {
        private readonly object _gate = new();
        private readonly List<DiscordActivity?> _calls = new();
        private readonly List<PublishPriority> _priorities = new();
        private readonly List<TaskCompletionSource<bool>> _waiters = new();

        public Func<DiscordActivity?, CancellationToken, PublishPriority, CancellationToken, Task<PublishOutcome>> Publisher =>
            Publish;

        public IReadOnlyList<DiscordActivity?> Calls
        {
            get
            {
                lock (_gate)
                {
                    return _calls.ToList();
                }
            }
        }

        public IReadOnlyList<PublishPriority> Priorities
        {
            get
            {
                lock (_gate)
                {
                    return _priorities.ToList();
                }
            }
        }

        private Task<PublishOutcome> Publish(
            DiscordActivity? activity,
            CancellationToken cancellationToken,
            PublishPriority priority,
            CancellationToken superseded)
        {
            lock (_gate)
            {
                _calls.Add(activity);
                _priorities.Add(priority);
                foreach (var waiter in _waiters)
                {
                    waiter.TrySetResult(true);
                }

                _waiters.Clear();
            }

            return Task.FromResult(PublishOutcome.Accepted);
        }

        public Task WaitForCallsAsync(int count)
        {
            Task wait;
            lock (_gate)
            {
                if (_calls.Count >= count)
                {
                    return Task.CompletedTask;
                }

                var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add(waiter);
                wait = waiter.Task;
            }

            return wait.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
