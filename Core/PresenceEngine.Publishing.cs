using UniversalPresence.Configuration;
using UniversalPresence.Diagnostics;
using UniversalPresence.Discord;
using UniversalPresence.Infrastructure;
using UniversalPresence.Media;

namespace UniversalPresence.Core;

/// <summary>
/// Cola de publicación: solo hay una actividad pendiente (la última gana), prioridades
/// para no gastar el cupo de Discord, anclas de la barra y resincronización automática.
/// </summary>
public sealed partial class PresenceEngine : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Ventana de asentamiento antes de enviar. Si el usuario salta varias canciones
    /// seguidas solo se manda la última: las intermedias no gastan huecos del límite de
    /// Discord (5 actualizaciones cada 20 s) ni llegan a verse.
    /// </summary>
    private static readonly TimeSpan PublishSettleWindow = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// Ventana de asentamiento para una portada o un icono que llegan después de publicar la
    /// canción. Una misma pista produce varias URLs seguidas (catálogo, subida propia, icono)
    /// en menos de un segundo; sin esta espera cada una gastaba un envío del límite de Discord
    /// y el siguiente cambio de canción podía quedarse esperando hasta 20 s.
    /// </summary>
    private static readonly TimeSpan CosmeticSettleWindow = TimeSpan.FromMilliseconds(1200);

    /// <summary>
    /// Margen que se espera a que Discord confirme una pista nueva antes de forzar un
    /// reenvío. Cubre el caso de un envío que se perdió (o se descartó) sin que el bucle
    /// se enterara: la canción que suena vuelve a publicarse sola.
    /// </summary>
    private static readonly TimeSpan AutoResyncGrace = TimeSpan.FromSeconds(1);

    private readonly object _publishGate = new();

    private Task? _publisher;

    private PublishRequest? _pendingPublish;

    private CancellationTokenSource? _inflightPublish;

    private volatile string? _inflightTrackKey;

    /// <summary>Última clave encolada (o enviada); el bucle compara la actividad contra ella.</summary>
    private volatile string? _desiredKey;

    /// <summary>Instante del último envío confirmado, en epoch ms (0 = todavía ninguno).</summary>
    private long _publishedAtUnixMs;
    // Ancla de la última actividad enviada: sirve para detectar que la posición real se
    // alejó de la que Discord está dibujando y reenviar los timestamps. Posición e instante
    // van juntos en un solo objeto porque el publicador la escribe y el bucle la lee sin
    // bloqueo: con campos sueltos se podía leer una posición nueva con un instante viejo y
    // reenviar la barra por una deriva que no existía.
    private volatile PublishAnchor? _publishAnchor;
    // Clave de la última actividad CONFIRMADA por Discord (no la encolada). Es la base de
    // la resincronización automática: si la canción que suena no coincide con esta clave y
    // no hay nada pendiente en la cola, el envío se perdió y hay que forzarlo.
    private volatile string? _publishedKey;

    // Clave cuyo último envío rechazó explícitamente Discord: evita reenviar el mismo
    // payload inválido en cada vuelta del bucle hasta que cambie algo o se fuerce resync.
    private volatile string? _rejectedKey;

    private volatile string? _publishedTrackKey;

    // Parte visible de la actividad SIN las imágenes (pista, texto y estado). Si solo cambian
    // la portada o el icono, la actividad publicada sigue siendo la misma canción.
    private volatile string? _publishedTextKey;

    private string? _unconfirmedKey;

    private DateTimeOffset _unconfirmedSince = DateTimeOffset.MinValue;

    private DateTimeOffset _lastDriftResyncAt = DateTimeOffset.MinValue;

    private DateTimeOffset _nextPeriodicResync = DateTimeOffset.MinValue;

    /// <summary>
    /// Comprobación periódica de la barra: cualquier desviación de más de 400 ms se
    /// reenvía. Se llama cada <see cref="AppOptions.ResyncEverySeconds"/> segundos.
    /// </summary>
    private bool HasPeriodicProgressDrift(MediaSnapshot snapshot)
    {
        var anchor = _publishAnchor;

        if (anchor is null
            || _publishedAtUnixMs == 0
            || snapshot.Duration <= TimeSpan.Zero
            || !string.Equals(_publishedTrackKey, TrackKey(snapshot), StringComparison.Ordinal))
        {
            return false;
        }

        return IsProgressDesync(
            anchor.Position,
            anchor.At,
            snapshot.Position,
            DateTimeOffset.UtcNow,
            snapshot.Status,
            ProgressResyncThreshold);
    }

    /// <summary>Desviación mínima de la barra que merece un reenvío de timestamps.</summary>
    internal static readonly TimeSpan ProgressResyncThreshold = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// True cuando la posición real se separó de la que Discord está dibujando. La barra se
    /// dibuja desde un par absoluto start/end, así que una desviación mayor que el umbral
    /// significa que el reloj publicado ya no coincide con el audio.
    /// </summary>
    internal static bool IsProgressDesync(
        TimeSpan publishedPosition,
        DateTimeOffset anchorAt,
        TimeSpan actualPosition,
        DateTimeOffset now,
        PlaybackState status,
        TimeSpan threshold)
    {
        var expected = status == PlaybackState.Playing
            ? publishedPosition + (now - anchorAt)
            : publishedPosition;
        var difference = (actualPosition - expected).Duration();

        return difference > threshold && difference < TimeSpan.FromMinutes(30);
    }

    /// <summary>
    /// True cuando la posición real se alejó más de 2,5 s de la que Discord está dibujando
    /// a partir del último envío. Es la red de seguridad para reproductores que no emiten
    /// eventos de timeline: la barra se resincroniza sin esperar al latido.
    /// </summary>
    private bool HasProgressDrift(MediaSnapshot? snapshot)
    {
        var anchor = _publishAnchor;

        if (!_options.ResyncProgressDrift
            || anchor is null
            || _publishedAtUnixMs == 0
            || snapshot is not { Status: PlaybackState.Playing }
            || snapshot.Duration <= TimeSpan.Zero
            || !string.Equals(_publishedTrackKey, TrackKey(snapshot), StringComparison.Ordinal))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;

        // Red de seguridad para reproductores que no avisan de los seeks: se reenvía en
        // cuanto la barra se separa 2,5 s, como mucho una vez cada 5 s (un reproductor con
        // proyección mala no debe consumir el límite de Discord a base de reenvíos).
        if (now - _lastDriftResyncAt < TimeSpan.FromSeconds(5))
        {
            return false;
        }

        var expected = anchor.Position + (now - anchor.At);
        var difference = (snapshot.Position - expected).Duration();

        if (difference > TimeSpan.FromSeconds(2.5)
            && difference < TimeSpan.FromMinutes(30))
        {
            _lastDriftResyncAt = now;
            return true;
        }

        return false;
    }

    private void OnDiscordStateChanged()
    {
        // Lo que Discord muestra ya no es de fiar: se olvida la confirmación. Pero no se
        // invalida la actividad encolada si hay un envío en curso (al conectar): eso
        // provocaba un reenvío duplicado de la misma canción justo después de publicarla.
        _publishedKey = null;
        _rejectedKey = null;
        _publishedTrackKey = null;
        _publishedTextKey = null;
        _publishedAtUnixMs = 0;
        _publishAnchor = null;
        _unconfirmedKey = null;

        if (_discord.State != DiscordConnectionState.Connected || IsPublishIdle())
        {
            _desiredKey = null;
        }

        _signal.Set();
        Updated?.Invoke();
    }

    /// <summary>
    /// True cuando la pista que suena no es la confirmada por Discord y la cola está
    /// vacía: el envío se perdió y hay que forzarlo (resync automático).
    /// </summary>
    private bool ShouldAutoResync(MediaSnapshot? snapshot, string key)
    {
        if (snapshot is not { IsActive: true })
        {
            _unconfirmedKey = null;
            return false;
        }

        if (string.Equals(key, _publishedKey, StringComparison.Ordinal)
            || string.Equals(key, _rejectedKey, StringComparison.Ordinal))
        {
            _unconfirmedKey = null;
            return false;
        }

        var now = DateTimeOffset.UtcNow;

        if (!string.Equals(key, _unconfirmedKey, StringComparison.Ordinal))
        {
            _unconfirmedKey = key;
            _unconfirmedSince = now;
            return false;
        }

        if (now - _unconfirmedSince < AutoResyncGrace
            || !string.Equals(key, _desiredKey, StringComparison.Ordinal)
            || !IsPublishIdle())
        {
            return false;
        }

        // Se reinicia el margen para no repetir el aviso en cada vuelta si el reenvío
        // tampoco se confirma (por ejemplo, con Discord cerrado).
        _unconfirmedSince = now;
        return true;
    }

    private bool IsPublishIdle()
    {
        lock (_publishGate)
        {
            return _pendingPublish is null && _inflightPublish is null;
        }
    }

    /// <summary>
    /// Encola la última actividad a publicar. Solo hay un hueco: lo que llegue después
    /// sustituye a lo anterior, porque en Discord solo se ve el estado final.
    /// </summary>
    /// <summary>Referencia de la última petición registrada esperando la ventana de asentamiento.</summary>
    private PublishRequest? _diagSettleRequest;

    internal void RequestPublish(
        DiscordActivity? activity,
        string key,
        PublishPriority priority,
        TimeSpan position = default,
        DateTimeOffset capturedAt = default,
        string trackKey = "",
        string textKey = "",
        TimeSpan settle = default)
    {
        if (capturedAt == default)
        {
            capturedAt = DateTimeOffset.UtcNow;
        }

        CancellationTokenSource? inflight;
        string? inflightTrackKey;
        bool hadPending;
        string? previousDesired;

        lock (_publishGate)
        {
            hadPending = _pendingPublish is not null;
            previousDesired = _desiredKey;
            _pendingPublish = new PublishRequest(
                activity, key, priority, DateTimeOffset.UtcNow, position, capturedAt, trackKey, textKey, settle);
            inflight = _inflightPublish;
            inflightTrackKey = _inflightTrackKey;
        }

        _desiredKey = key;

        // Solo se abandona un envío en curso cuando la canción es distinta: un cambio de
        // pista debe verse ya. Si la pista es la misma (portada, icono, reanclaje de barra)
        // no se cancela la espera del hueco de Discord, porque cancelarla reiniciaba el
        // reloj del límite (20 s) y la presencia se quedaba congelada hasta pausar y dar
        // play. La actualización nueva queda en cola y se envía en cuanto se libere el
        // hueco, sin perder el tiempo ya esperado.
        var differentTrack = inflight is not null
            && !string.Equals(inflightTrackKey, trackKey, StringComparison.Ordinal);

        if (differentTrack)
        {
            try
            {
                inflight!.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // El publicador ya terminó ese envío.
            }
        }

        PlayCountDiag.Log(_log, _playCountDiag,
            $"publish.requested priority={priority} hasActivity={activity is not null} " +
            $"counterInState={activity?.State?.Contains('×') == true} " +
            $"desiredChanged={!string.Equals(previousDesired, key, StringComparison.Ordinal)} " +
            $"replacedPending={hadPending} cancelsInflight={differentTrack} " +
            $"settleMs={(int)(settle > TimeSpan.Zero ? settle : PublishSettleWindow).TotalMilliseconds}");

        _publishSignal.Set();
    }

    internal async Task PublishLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                PublishRequest? request;

                lock (_publishGate)
                {
                    request = _pendingPublish;
                }

                if (request is null)
                {
                    await _publishSignal.WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken)
                        .ConfigureAwait(false);
                    continue;
                }

                // Ventana de asentamiento: al saltar canciones en rápida sucesión solo se
                // envía la última, y las intermedias no consumen el límite de Discord.
                var settle = request.Settle > TimeSpan.Zero ? request.Settle : PublishSettleWindow;
                var remaining = settle - (DateTimeOffset.UtcNow - request.QueuedAt);
                if (remaining > TimeSpan.Zero)
                {
                    // La espera se corta en cuanto llega otra petición: una portada en su
                    // ventana cosmética de 1,2 s no debe retrasar el cambio de canción que
                    // llega justo después. Al despertar se recalcula el margen con la
                    // petición más reciente.
                    await Task.WhenAny(
                            Task.Delay(remaining, cancellationToken),
                            _publishSignal.WaitAsync(remaining, cancellationToken))
                        .ConfigureAwait(false);
                    if (!ReferenceEquals(_diagSettleRequest, request))
                    {
                        _diagSettleRequest = request;
                        PlayCountDiag.Log(_log, _playCountDiag,
                            $"publish.pending reason=settle priority={request.Priority} " +
                            $"counterInState={request.Activity?.State?.Contains('×') == true} " +
                            $"remainingMs={(int)Math.Ceiling(remaining.TotalMilliseconds)}");
                    }

                    continue;
                }

                using var supersede = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                lock (_publishGate)
                {
                    _inflightPublish = supersede;
                    _inflightTrackKey = request.TrackKey;
                }

                var outcome = PublishOutcome.RetryableFailure;

                PlayCountDiag.Log(_log, _playCountDiag,
                    $"publish.attempt priority={request.Priority} " +
                    $"hasActivity={request.Activity is not null} " +
                    $"counterInState={request.Activity?.State?.Contains('×') == true}");

                try
                {
                    outcome = _publishOverride is not null
                        ? await _publishOverride(
                                request.Activity, cancellationToken, request.Priority, supersede.Token)
                            .ConfigureAwait(false)
                        : await _discord
                            .PublishAsync(request.Activity, cancellationToken, request.Priority, supersede.Token)
                            .ConfigureAwait(false);
                }
                finally
                {
                    lock (_publishGate)
                    {
                        _inflightPublish = null;
                        _inflightTrackKey = null;

                        if (ReferenceEquals(_pendingPublish, request))
                        {
                            _pendingPublish = null;
                        }

                        // Se confirma bajo el mismo bloqueo que el estado de la cola: el
                        // bucle nunca ve «nada pendiente» con una clave antigua y no fuerza
                        // un reenvío duplicado.
                        if (outcome == PublishOutcome.Accepted)
                        {
                            _publishedKey = request.Key;
                            _rejectedKey = null;
                            _publishedTextKey = request.Activity is null ? null : request.TextKey;
                        }
                        else if (outcome == PublishOutcome.Rejected && !supersede.IsCancellationRequested)
                        {
                            _rejectedKey = request.Key;
                        }
                    }
                }

                PlayCountDiag.Log(_log, _playCountDiag,
                    $"publish.result outcome={outcome} " +
                    $"status={DescribeOutcome(outcome, supersede.IsCancellationRequested)} " +
                    $"counterInState={request.Activity?.State?.Contains('×') == true} " +
                    $"superseded={supersede.IsCancellationRequested}");

                if (outcome == PublishOutcome.Accepted)
                {
                    _publishedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                    // «Resincronizar ahora»: el aviso de la bandeja sale cuando Discord
                    // acepta la actividad, no en el momento de pulsar el botón.
                    if (Interlocked.Exchange(ref _manualResync, 0) == 1)
                    {
                        ResyncFinished?.Invoke(true);
                    }

                    if (request.Activity is not null)
                    {
                        _publishedTrackKey = request.TrackKey;
                        // Los timestamps de reproducción están anclados a CapturedAt; los de
                        // pausa se desplazan al instante real del envío (ShiftTimestampsToNow),
                        // así que el ancla de deriva debe usar ese mismo instante.
                        _publishAnchor = new PublishAnchor(
                            request.Position,
                            request.Activity.FrozenTimestamps ? DateTimeOffset.UtcNow : request.CapturedAt);
                    }
                    else
                    {
                        _publishAnchor = null;
                        _publishedTrackKey = null;
                    }
                }
                else if (outcome == PublishOutcome.Rejected && !supersede.IsCancellationRequested)
                {
                    // Discord rechazó este payload concreto: mantenemos _desiredKey para no
                    // reenviar exactamente lo mismo cada 500 ms hasta que cambie la pista o portada.
                    if (Interlocked.Exchange(ref _manualResync, 0) == 1)
                    {
                        ResyncFinished?.Invoke(false);
                    }
                }
                else if (!supersede.IsCancellationRequested)
                {
                    // Discord no estaba disponible: que el bucle lo vuelva a intentar.
                    // También para los borrados (Activity null): si no, un "quitar la
                    // presencia" fallido dejaría la canción anterior fija en Discord.
                    _desiredKey = null;

                    if (Interlocked.Exchange(ref _manualResync, 0) == 1)
                    {
                        ResyncFinished?.Invoke(false);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Warn($"Error publicando la actividad: {ex.Message}");
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Etiqueta del resultado real devuelto por el servicio de Discord.</summary>
    private static string DescribeOutcome(PublishOutcome outcome, bool superseded) => outcome switch
    {
        PublishOutcome.Accepted => "accepted-by-service",
        PublishOutcome.Rejected => "rejected-by-service",
        _ when superseded => "discarded-superseded",
        _ => "failed-retryable",
    };

    /// <summary>Posición publicada y el instante al que corresponde (se leen siempre juntos).</summary>
    private sealed record PublishAnchor(TimeSpan Position, DateTimeOffset At);

    private sealed record PublishRequest(
        DiscordActivity? Activity,
        string Key,
        PublishPriority Priority,
        DateTimeOffset QueuedAt,
        TimeSpan Position,
        DateTimeOffset CapturedAt,
        string TrackKey,
        string TextKey,
        TimeSpan Settle);
}
