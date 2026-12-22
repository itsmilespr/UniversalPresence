using System.Collections.Concurrent;
using UniversalPresence.Configuration;
using UniversalPresence.Diagnostics;
using UniversalPresence.Infrastructure;
using UniversalPresence.Media;

namespace UniversalPresence.Core;

/// <summary>
/// Estado de la pista: identidad, seeks, reanudación, contador de repeticiones, hueco de
/// metadatos al cambiar de canción y artistas invitados de Deezer.
/// </summary>
public sealed partial class PresenceEngine : IAsyncDisposable, IDisposable
{
    /// <summary>Posición máxima al principio de la pista para considerar un reinicio.</summary>
    private static readonly TimeSpan RestartWindow = TimeSpan.FromSeconds(3);

    /// <summary>Tiempo máximo para confirmar que una canción volvió de verdad al principio.</summary>
    private static readonly TimeSpan RepeatConfirmationWindow = TimeSpan.FromSeconds(5);

    /// <summary>Tiempo mínimo desde el salto al principio antes de confirmar la repetición.</summary>
    private static readonly TimeSpan RepeatConfirmationMinElapsed = TimeSpan.FromMilliseconds(800);

    /// <summary>Tolerancia de duración para considerar la misma pista (pequeños cambios del reproductor).</summary>
    private static readonly TimeSpan DurationIdentityTolerance = TimeSpan.FromSeconds(5);

    /// <summary>Margen mínimo y máximo alrededor del final para considerar que la pista terminó.</summary>
    private static readonly TimeSpan EndMarginMin = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EndMarginMax = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan ArtistDisplayNegativeTtl = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, ArtistDisplayEntry> _artistDisplayCache = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, byte> _artistLookupsInFlight = new(StringComparer.Ordinal);
    // Seeks detectados por SMTC y último reenvío de la red de seguridad por deriva.
    private long _seenSeekRevision;

    /// <summary>Desde cuándo la sesión activa se queda sin metadatos a mitad de cambio de pista.</summary>
    private DateTimeOffset _metadataGapSince = DateTimeOffset.MinValue;

    private int _playCount;

    // Última lectura con identidad válida usada para el conteo. Un hueco momentáneo de
    // metadatos (título/artista vacíos) no debe borrar la pista ni reiniciar el contador.
    private MediaSnapshot? _lastCountedSnapshot;

    // Confirmación de repetición: una sola lectura con la posición en 0 no basta, porque
    // mover la barra hacia atrás (o un fallo momentáneo del reproductor) también lo parece.
    private string _repeatCandidateKey = "";

    private DateTimeOffset _repeatCandidateAt = DateTimeOffset.MinValue;

    private TimeSpan _repeatCandidatePosition;

    // Evita repetir la misma línea de diagnóstico de un candidato rechazado en cada vuelta.
    private bool _diagCandidateLogged;

    /// <summary>
    /// Spotify solo entrega el artista principal en SMTC. Se completa la línea de artista
    /// con la lista de Deezer sin tocar los campos de identidad (historial, portada,
    /// de-duplicación), que siguen usando el artista reportado por Windows.
    /// </summary>
    private MediaSnapshot? ApplyArtistDisplay(MediaSnapshot? snapshot)
    {
        if (snapshot is null || !snapshot.IsActive)
        {
            return snapshot;
        }

        // Spotify omite a los invitados; los navegadores y algunos reproductores no
        // informan de la duración. Deezer resuelve ambos datos en la misma consulta.
        var wantsArtist = IsSpotify(snapshot) && string.IsNullOrWhiteSpace(snapshot.ArtistDisplay);
        var wantsDuration = snapshot.Duration <= TimeSpan.Zero
            && !string.IsNullOrWhiteSpace(snapshot.Title)
            && !string.IsNullOrWhiteSpace(snapshot.Artist);

        if (!wantsArtist && !wantsDuration)
        {
            return snapshot;
        }

        var key = TrackKey(snapshot);
        if (_artistDisplayCache.TryGetValue(key, out var cached))
        {
            var enriched = ApplyTrackInfo(snapshot, cached);
            if (enriched is not null)
            {
                return enriched;
            }

            // Una respuesta negativa se respeta un rato, pero no para siempre: un fallo
            // puntual de Deezer no debe dejar la pista sin datos hasta reiniciar.
            if (DateTimeOffset.UtcNow - cached.At < ArtistDisplayNegativeTtl)
            {
                return snapshot;
            }

            _artistDisplayCache.TryRemove(key, out _);
        }

        if (_artistLookupsInFlight.TryAdd(key, 0))
        {
            _ = Task.Run(() => ResolveArtistDisplayAsync(snapshot, key));
        }

        return snapshot;
    }

    /// <summary>Aplica lo que la consulta aporte de verdad, o null si no cambia nada.</summary>
    private MediaSnapshot? ApplyTrackInfo(MediaSnapshot snapshot, ArtistDisplayEntry entry)
    {
        var result = snapshot;
        var changed = false;

        if (IsSpotify(snapshot)
            && string.IsNullOrWhiteSpace(snapshot.ArtistDisplay)
            && !string.IsNullOrWhiteSpace(entry.Display))
        {
            result = result with { ArtistDisplay = entry.Display };
            changed = true;
        }

        // La duración del catálogo solo rellena un hueco: nunca sustituye la que el
        // reproductor ya informa (podría ser una edición distinta).
        if (result.Duration <= TimeSpan.Zero
            && entry.Duration is { } duration
            && duration > TimeSpan.Zero)
        {
            result = result with { Duration = duration };
            changed = true;
            _log.Debug($"Duración completada desde Deezer para «{snapshot.Title}»: {duration.TotalSeconds:0} s.");
        }

        return changed ? result : null;
    }

    private async Task ResolveArtistDisplayAsync(MediaSnapshot snapshot, string key)
    {
        try
        {
            var info = await _artistLookup
                .ResolveInfoAsync(snapshot.Title, snapshot.Artist, _cts.Token)
                .ConfigureAwait(false);

            if (_artistDisplayCache.Count >= 256)
            {
                _artistDisplayCache.Clear();
            }

            var entry = new ArtistDisplayEntry(
                info?.ArtistDisplay ?? "",
                info?.Duration,
                DateTimeOffset.UtcNow);

            _artistDisplayCache[key] = entry;

            if (info is null)
            {
                return;
            }

            // Si mientras tanto empezó otra canción, el resultado se guarda para esa
            // pista pero no se republica la que ya no suena.
            if (_lastSnapshot is { } current
                && string.Equals(TrackKey(current), key, StringComparison.Ordinal)
                && ApplyTrackInfo(current, entry) is not null)
            {
                Interlocked.Exchange(ref _forceRepublish, 1);
                _signal.Set();
            }
        }
        catch (OperationCanceledException)
        {
            // cerrando
        }
        catch (Exception ex)
        {
            _log.Debug($"No se pudieron completar los datos de la pista: {ex.Message}");
        }
        finally
        {
            _artistLookupsInFlight.TryRemove(key, out _);
        }
    }

    private static bool IsSpotify(MediaSnapshot snapshot) =>
        snapshot.PlayerName.Contains("Spotify", StringComparison.OrdinalIgnoreCase)
        || snapshot.AppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True cuando la misma pista sigue sonando pero la posición pegó un salto: reinicio
    /// desde 0 (la misma canción otra vez) o un salto en la barra. Discord conserva el
    /// reloj que ya tiene, así que hay que reenviar los timestamps.
    /// </summary>
    private static bool PositionJumped(MediaSnapshot? previous, MediaSnapshot? current)
    {
        if (previous is null || current is null)
        {
            return false;
        }

        if (previous.Status != PlaybackState.Playing || current.Status != PlaybackState.Playing)
        {
            return false;
        }

        if (!SameMediaTrack(previous, current))
        {
            return false;
        }

        var delta = current.Position - previous.Position;

        // Hacia atrás más de 1,5 s = reinicio; hacia adelante más de 5 s = salto manual.
        return delta < TimeSpan.FromSeconds(-1.5) || delta > TimeSpan.FromSeconds(5);
    }

    private bool IsResumeOfSameTrack(MediaSnapshot? previous, MediaSnapshot? current)
    {
        if (previous is null || current is null)
        {
            return false;
        }

        var wasPaused = previous.Status == PlaybackState.Paused
            || (previous.Status == PlaybackState.Stopped && _options.TreatStoppedAsPaused);

        return wasPaused
            && current.Status == PlaybackState.Playing
            && string.Equals(previous.AppUserModelId, current.AppUserModelId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(previous.Title, current.Title, StringComparison.Ordinal)
            && (previous.Duration <= TimeSpan.Zero
                || current.Duration <= TimeSpan.Zero
                || (previous.Duration - current.Duration).Duration() <= TimeSpan.FromSeconds(2));
    }

    /// <summary>Conteo actual de reproducciones consecutivas (solo pruebas y diagnóstico).</summary>
    internal int PlayCount => _playCount;

    /// <summary>
    /// Normaliza texto para comparar identidad de pista: recorta, colapsa espacios y pasa a
    /// minúsculas. No quita acentos ni signos para no confundir canciones distintas.
    /// </summary>
    internal static string NormalizeIdentityText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts).ToLowerInvariant();
    }

    /// <summary>True cuando la instantánea tiene al menos título o artista para identificar la pista.</summary>
    internal static bool HasTrackIdentity(MediaSnapshot? snapshot) =>
        snapshot is not null
        && (!string.IsNullOrWhiteSpace(snapshot.Title) || !string.IsNullOrWhiteSpace(snapshot.Artist));

    /// <summary>
    /// Detecta el instante en que un reproductor cambia de pista pero todavía no ha
    /// publicado título ni artista (durante unos milisegundos la sesión queda vacía).
    /// Se mantiene la presencia anterior un máximo de 1 s para no enseñar un hueco.
    /// </summary>
    private bool IsTransientMetadataGap(MediaSnapshot? current, MediaSnapshot? previous) =>
        IsTransientMetadataGap(current, previous, DateTimeOffset.UtcNow);

    internal bool IsTransientMetadataGap(MediaSnapshot? current, MediaSnapshot? previous, DateTimeOffset now)
    {
        if (current is null
            || current.Status != PlaybackState.Playing
            || HasTrackIdentity(current))
        {
            _metadataGapSince = DateTimeOffset.MinValue;
            return false;
        }

        if (previous is null
            || !HasTrackIdentity(previous)
            || !string.Equals(previous.AppUserModelId, current.AppUserModelId, StringComparison.OrdinalIgnoreCase))
        {
            _metadataGapSince = DateTimeOffset.MinValue;
            return false;
        }

        if (_metadataGapSince == DateTimeOffset.MinValue)
        {
            _metadataGapSince = now;
        }

        return now - _metadataGapSince < TimeSpan.FromMilliseconds(1000);
    }

    /// <summary>
    /// Mantiene el contador de reproducciones consecutivas de la misma canción.
    ///
    /// Una repetición se cuenta cuando la pista vuelve al principio después de haber sonado
    /// de verdad, y solo tras confirmarla en la lectura siguiente: así mover la barra hacia
    /// atrás, un salto de posición o un dato momentáneo en 0:00 no suman una reproducción
    /// que nunca ocurrió (el bug de las canciones que solo habían sonado una vez).
    /// </summary>
    private void UpdatePlayCount(MediaSnapshot? previous, MediaSnapshot? current, bool seeked) =>
        UpdatePlayCount(previous, current, seeked, DateTimeOffset.UtcNow);

    internal void UpdatePlayCount(
        MediaSnapshot? previous,
        MediaSnapshot? current,
        bool seeked,
        DateTimeOffset now)
    {
        if (current is null || !current.IsActive)
        {
            // Sin música se conserva el conteo por si vuelve la misma canción.
            if (previous is { IsActive: true })
            {
                PlayCountDiag.Log(_log, _playCountDiag,
                    $"track.inactive aumid={PlayCountDiag.SnapshotAumid(previous)} " +
                    $"statusNow={PlayCountDiag.SnapshotStatus(current)} playCount={_playCount}");
            }

            return;
        }

        if (!HasTrackIdentity(current))
        {
            // Metadatos incompletos: no se toca el contador ni se pierde la última pista
            // conocida. Cuando llegue el título o el artista se retoma la comparación.
            if (previous is not null && HasTrackIdentity(previous))
            {
                PlayCountDiag.Log(_log, _playCountDiag,
                    $"track.metadata-incomplete aumid={current.AppUserModelId} " +
                    $"status={current.Status} playCount={_playCount}");
            }

            return;
        }

        // Si la lectura anterior se quedó sin metadatos o sin reproducción activa (por
        // ejemplo un Stopped momentáneo al terminar la pista, con la posición a 0), se
        // compara con la última lectura activa válida: así ese parpadeo no borra la
        // repetición ni reinicia el contador de la misma canción.
        var reference = previous is not null && HasTrackIdentity(previous) && previous.IsActive
            ? previous
            : _lastCountedSnapshot;

        if (reference is null || !SameTrackForCounting(reference, current))
        {
            var before = _playCount;
            _playCount = 1;
            ClearRepeatCandidate();
            _lastCountedSnapshot = current;
            PlayCountDiag.Log(_log, _playCountDiag,
                $"track.change aumid={current.AppUserModelId} " +
                $"reason={(reference is null ? "no-reference" : "identity-changed")} " +
                $"status={current.Status} posPrev={PlayCountDiag.Position(reference?.Position)} " +
                $"posNow={PlayCountDiag.Position(current.Position)} " +
                $"durPrev={PlayCountDiag.Position(reference?.Duration)} " +
                $"durNow={PlayCountDiag.Position(current.Duration)} " +
                $"elapsedMs={(int)Math.Max(0, (now - current.CapturedAt).TotalMilliseconds)} " +
                $"seeked={seeked} playCount={before}->1");
            return;
        }

        if (_playCount <= 0)
        {
            _playCount = 1;
        }

        _lastCountedSnapshot = current;

        if (current.Status != PlaybackState.Playing)
        {
            return;
        }

        if (StartedOver(reference, current))
        {
            var reachedEnd = ReachedTrackEnd(reference, now);
            PlayCountDiag.Log(_log, _playCountDiag,
                $"startedover result=True reason={StartedOverReason(reference, current)} " +
                $"aumid={current.AppUserModelId} statusPrev={reference.Status} " +
                $"posPrev={PlayCountDiag.Position(reference.Position)} " +
                $"posNow={PlayCountDiag.Position(current.Position)} " +
                $"durPrev={PlayCountDiag.Position(reference.Duration)} " +
                $"durNow={PlayCountDiag.Position(current.Duration)} " +
                $"elapsedMs={(int)Math.Max(0, (now - reference.CapturedAt).TotalMilliseconds)} " +
                $"seeked={seeked} reachedEnd={reachedEnd} playCount={_playCount}");

            // Un seek explícito hacia el principio a mitad de pista es, casi siempre, un
            // arrastre manual de la barra: no se cuenta salvo que la pista ya hubiera
            // llegado al final (o que la lectura anterior sea tan antigua que la pista
            // necesariamente terminó durante el hueco). Sin ese matiz, un reinicio
            // legítimo del reproductor con más de cinco segundos restantes se perdía.
            if (seeked && !reachedEnd)
            {
                ClearRepeatCandidate();
                PlayCountDiag.Log(_log, _playCountDiag,
                    $"candidate.discarded reason=seek-before-end seeked={seeked} " +
                    $"reachedEnd={reachedEnd} posPrev={PlayCountDiag.Position(reference.Position)} " +
                    $"posNow={PlayCountDiag.Position(current.Position)} playCount={_playCount}");
                return;
            }

            // Todavía no se cuenta: se confirma con la lectura siguiente.
            _repeatCandidateKey = TrackKey(current);
            _repeatCandidateAt = now;
            _repeatCandidatePosition = current.Position;
            _diagCandidateLogged = false;
            PlayCountDiag.Log(_log, _playCountDiag,
                $"candidate.created aumid={current.AppUserModelId} " +
                $"posNow={PlayCountDiag.Position(current.Position)} " +
                $"durNow={PlayCountDiag.Position(current.Duration)} " +
                $"seeked={seeked} reachedEnd={reachedEnd} playCount={_playCount}");
            return;
        }

        if (current.Position <= RestartWindow)
        {
            PlayCountDiag.Log(_log, _playCountDiag,
                $"startedover result=False reason={StartedOverReason(reference, current)} " +
                $"aumid={current.AppUserModelId} statusPrev={reference.Status} " +
                $"posPrev={PlayCountDiag.Position(reference.Position)} " +
                $"posNow={PlayCountDiag.Position(current.Position)} " +
                $"durPrev={PlayCountDiag.Position(reference.Duration)} " +
                $"durNow={PlayCountDiag.Position(current.Duration)} " +
                $"elapsedMs={(int)Math.Max(0, (now - reference.CapturedAt).TotalMilliseconds)} " +
                $"seeked={seeked} reachedEnd={ReachedTrackEnd(reference, now)} playCount={_playCount}");
        }

        if (_repeatCandidateKey.Length == 0)
        {
            return;
        }

        if (!string.Equals(_repeatCandidateKey, TrackKey(current), StringComparison.Ordinal))
        {
            if (!_diagCandidateLogged)
            {
                _diagCandidateLogged = true;
                PlayCountDiag.Log(_log, _playCountDiag,
                    $"candidate.cancelled reason=identity-changed aumid={current.AppUserModelId} " +
                    $"posNow={PlayCountDiag.Position(current.Position)} playCount={_playCount}");
            }

            return;
        }

        var elapsed = now - _repeatCandidateAt;

        if (elapsed > RepeatConfirmationWindow)
        {
            ClearRepeatCandidate();
            PlayCountDiag.Log(_log, _playCountDiag,
                $"candidate.cancelled reason=window-expired aumid={current.AppUserModelId} " +
                $"elapsedMs={(int)elapsed.TotalMilliseconds} playCount={_playCount}");
            return;
        }

        if (elapsed < RepeatConfirmationMinElapsed)
        {
            // Se espera a la lectura siguiente para no dar por buena una posición que aún
            // no ha demostrado que avanza (y para que el reproductor termine de publicar
            // los metadatos de la pista nueva).
            return;
        }

        // Sigue sonando desde el principio y la posición avanzó al ritmo real: era una
        // repetición de verdad. Si volvió a la posición anterior, era un fallo del reproductor.
        var expected = _repeatCandidatePosition + elapsed;
        if ((current.Position - expected).Duration() <= TimeSpan.FromSeconds(2))
        {
            var before = _playCount;
            _playCount++;
            ClearRepeatCandidate();
            PlayCountDiag.Log(_log, _playCountDiag,
                $"candidate.confirmed aumid={current.AppUserModelId} " +
                $"elapsedMs={(int)elapsed.TotalMilliseconds} " +
                $"expectedPos={PlayCountDiag.Position(expected)} " +
                $"posNow={PlayCountDiag.Position(current.Position)} " +
                $"playCount={before}->{_playCount}");
            _log.Debug($"Repetición confirmada de «{current.Title}»: ×{_playCount}.");
        }
        else if (!_diagCandidateLogged)
        {
            _diagCandidateLogged = true;
            PlayCountDiag.Log(_log, _playCountDiag,
                $"candidate.rejected reason=position-mismatch aumid={current.AppUserModelId} " +
                $"elapsedMs={(int)elapsed.TotalMilliseconds} " +
                $"expectedPos={PlayCountDiag.Position(expected)} " +
                $"posNow={PlayCountDiag.Position(current.Position)} playCount={_playCount}");
        }
    }

    /// <summary>Aplica el contador confirmado al snapshot que se entrega a la actividad.</summary>
    internal static MediaSnapshot? ApplyPlayCount(MediaSnapshot? snapshot, int playCount)
    {
        if (snapshot is null || !snapshot.IsActive)
        {
            return snapshot;
        }

        return snapshot with { PlayCount = playCount <= 0 ? 1 : playCount };
    }

    private static bool StartedOver(MediaSnapshot previous, MediaSnapshot current)
    {
        if (current.Position > RestartWindow)
        {
            return false;
        }

        // Hay que haber escuchado una parte real de la canción antes de que vuelva a
        // empezar; si no, cualquier corrección de posición sumaría una reproducción.
        var minimumListened = previous.Duration > TimeSpan.Zero
            ? TimeSpan.FromMilliseconds(Math.Min(10_000, previous.Duration.TotalMilliseconds / 2))
            : TimeSpan.FromSeconds(10);

        if (previous.Position < minimumListened)
        {
            return false;
        }

        if (previous.Status == PlaybackState.Playing)
        {
            return true;
        }

        // El reproductor dejó la pista al final (pausa o parada tras terminar): volver a
        // empezar sí es otra reproducción.
        return previous.Duration > TimeSpan.Zero
            && previous.Position >= previous.Duration - EndMarginMin;
    }

    /// <summary>Motivo técnico de la decisión de StartedOver, solo para el diagnóstico.</summary>
    private static string StartedOverReason(MediaSnapshot previous, MediaSnapshot current)
    {
        if (current.Position > RestartWindow)
        {
            return "position-above-restart-window";
        }

        var minimumListened = previous.Duration > TimeSpan.Zero
            ? TimeSpan.FromMilliseconds(Math.Min(10_000, previous.Duration.TotalMilliseconds / 2))
            : TimeSpan.FromSeconds(10);

        if (previous.Position < minimumListened)
        {
            return "previous-position-below-minimum-listened";
        }

        if (previous.Status == PlaybackState.Playing)
        {
            return "playing-before-restart";
        }

        if (previous.Duration > TimeSpan.Zero
            && previous.Position >= previous.Duration - EndMarginMin)
        {
            return "ended-before-restart";
        }

        return "inactive-before-restart-not-at-end";
    }

    /// <summary>
    /// Indica si la pista anterior ya había terminado (o estaba a punto) cuando volvió a
    /// empezar. Además de los últimos 5 s, acepta un margen relativo al final (hasta 15 s)
    /// para reinicios del reproductor antes del final por ediciones o silencios finales, y
    /// proyecta la posición si la lectura anterior es antigua (el bucle pudo perderse el
    /// final durante una pausa larga).
    /// </summary>
    private static bool ReachedTrackEnd(MediaSnapshot previous, DateTimeOffset now)
    {
        if (previous.Duration <= TimeSpan.Zero)
        {
            return false;
        }

        var relative = TimeSpan.FromMilliseconds(previous.Duration.TotalMilliseconds * 0.10);
        var margin = relative > EndMarginMin ? relative : EndMarginMin;
        if (margin > EndMarginMax)
        {
            margin = EndMarginMax;
        }

        var position = previous.Position;

        if (previous.Status == PlaybackState.Playing && previous.CapturedAt != default)
        {
            var elapsed = now - previous.CapturedAt;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(1))
            {
                position += elapsed;
            }
        }

        return position >= previous.Duration - margin;
    }

    private static bool SameTrackForCounting(MediaSnapshot previous, MediaSnapshot current)
    {
        if (!SameMediaTrack(previous, current))
        {
            return false;
        }

        // Dos versiones distintas pueden compartir título, artista y álbum (directo,
        // remaster, extended…). La duración las separa, con tolerancia para cambios
        // pequeños de duración reportados por el reproductor.
        return previous.Duration <= TimeSpan.Zero
            || current.Duration <= TimeSpan.Zero
            || (previous.Duration - current.Duration).Duration() <= DurationIdentityTolerance;
    }

    private void ClearRepeatCandidate()
    {
        _repeatCandidateKey = "";
        _repeatCandidateAt = DateTimeOffset.MinValue;
        _repeatCandidatePosition = TimeSpan.Zero;
        _diagCandidateLogged = false;
    }

    private sealed record ArtistDisplayEntry(string Display, TimeSpan? Duration, DateTimeOffset At);
}
