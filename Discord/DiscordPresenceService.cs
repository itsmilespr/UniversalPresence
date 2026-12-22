using UniversalPresence.Configuration;
using UniversalPresence.Diagnostics;
using UniversalPresence.Infrastructure;

namespace UniversalPresence.Discord;

/// <summary>
/// Qué cambia con este SET_ACTIVITY. Decide cuánto cupo del límite de Discord puede
/// gastar y con qué separación mínima, para que la información visible (canción, portada,
/// reproductor) nunca espere detrás de una resincronización de la barra.
/// </summary>
public enum PublishPriority
{
    /// <summary>Latido y reanclaje de pausa: solo mantienen viva la actividad.</summary>
    Background = 0,

    /// <summary>Solo timestamps (seek, deriva, resincronización periódica).</summary>
    Progress = 1,

    /// <summary>Cambió algo visible: pista, artista, portada, reproductor o estado.</summary>
    Content = 2,
}

/// <summary>Resultado de intentar publicar o limpiar una actividad en Discord.</summary>
public enum PublishOutcome
{
    /// <summary>Discord aceptó el envío (o no hace falta limpiar porque no hay conexión).</summary>
    Accepted,

    /// <summary>Discord rechazó el payload con un error; no debe reintentarse igual en bucle.</summary>
    Rejected,

    /// <summary>Fallo transitorio (sin conexión, timeout o reemplazo por otro envío).</summary>
    RetryableFailure,
}

/// <summary>
/// Keeps a Discord IPC connection alive: connects lazily, retries with exponential
/// backoff when Discord is closed, and throttles SET_ACTIVITY to Discord's limits.
/// </summary>
public sealed class DiscordPresenceService : IAsyncDisposable
{
    /// <summary>Discord acepta ~5 actualizaciones de actividad cada 20 s.</summary>
    private const int MaxSendsPerWindow = 5;

    private static readonly TimeSpan SendWindow = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Ventana del ritmo suave. Además del límite duro de Discord, la app evita gastar el
    /// cupo en microajustes: la barra y el latido salen como mucho dos veces cada 5 s.
    /// </summary>
    private static readonly TimeSpan SoftSendWindow = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Tiempo máximo para escribir una actividad en el pipe. Si Discord deja de leer (su
    /// cliente se cuelga, se está cerrando o actualizando), la escritura puede esperar para
    /// siempre y el publicador entero se queda bloqueado: la presencia ya no cambia hasta
    /// reiniciar la app. Al agotarse se descarta la conexión y se reconecta.
    /// </summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(3);

    private readonly AppOptions _options;
    private readonly Log _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _retryGate = new();
    private readonly Queue<DateTimeOffset> _recentSends = new();
    private readonly Queue<DateTimeOffset> _recentSendsSoft = new();

    private DiscordIpcClient? _client;
    private DateTimeOffset _lastSentAt = DateTimeOffset.MinValue;
    private DateTimeOffset _nextAttemptAt = DateTimeOffset.MinValue;
    private TimeSpan _backoff = TimeSpan.FromSeconds(1);
    private volatile DiscordConnectionState _state = DiscordConnectionState.Disconnected;
    private bool _disposed;

    public DiscordPresenceService(AppOptions options, Log log)
    {
        _options = options;
        _log = log;
    }

    public DiscordConnectionState State => _state;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.DiscordClientId);

    public event Action? StateChanged;

    /// <summary>
    /// Publishes <paramref name="activity"/>, or clears the presence when it is null.
    /// </summary>
    /// <param name="priority">
    /// El contenido visible cambió (pista, reproductor o portada): se envía en cuanto la
    /// ventana de 5 actualizaciones / 20 s lo permite, sin esperar MinUpdateIntervalMs.
    /// </param>
    /// <param name="superseded">
    /// Se cancela cuando llega una actividad más nueva mientras esta espera hueco en el
    /// límite de Discord. En ese caso la actual se descarta sin gastar una actualización:
    /// solo importa la última (saltar canciones rápido no debe encolar estados viejos).
    /// </param>
    public async Task<PublishOutcome> PublishAsync(
        DiscordActivity? activity,
        CancellationToken cancellationToken,
        PublishPriority priority = PublishPriority.Background,
        CancellationToken superseded = default)
    {
        if (!IsConfigured)
        {
            SetState(DiscordConnectionState.Disabled);
            return PublishOutcome.RetryableFailure;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (activity is null)
            {
                // Sin conexión no hay nada que limpiar: Discord borra la actividad al
                // cerrarse el pipe. Con conexión, un fallo sí debe reintentarse (antes se
                // daba por bueno y la canción anterior se quedaba fija).
                if (_client is not { IsConnected: true })
                {
                    return PublishOutcome.Accepted;
                }

                // Quitar la presencia también gasta uno de los cinco huecos de 20 s; sin
                // esperarlo, el envío podía ser rechazado y la canción anterior se quedaba
                // fija hasta el siguiente intento. Es un cambio visible: prioridad de contenido.
                using var clearSlot = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    superseded);

                try
                {
                    await WaitForSendSlotAsync(PublishPriority.Content, clearSlot.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    PlayCountDiag.Log(_log, $"discord.discarded reason=clear-superseded");
                    _log.Debug("Clear discarded: a newer activity arrived before it was sent.");
                    return PublishOutcome.RetryableFailure;
                }

                try
                {
                    var cleared = await SendActivityAsync(null, cancellationToken).ConfigureAwait(false);
                    RecordSend();

                    if (cleared)
                    {
                        return PublishOutcome.Accepted;
                    }

                    if (_client is not { IsConnected: true })
                    {
                        await DropClientAsync().ConfigureAwait(false);
                        SetState(DiscordConnectionState.Disconnected);
                        ScheduleRetry();
                        return PublishOutcome.RetryableFailure;
                    }

                    _log.Warn("Discord no aplicó el borrado de la actividad.");
                    return PublishOutcome.Rejected;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"No se pudo limpiar la actividad: {ex.Message}");
                    await DropClientAsync().ConfigureAwait(false);
                    SetState(DiscordConnectionState.Disconnected);
                    ScheduleRetry();
                    return PublishOutcome.RetryableFailure;
                }
            }

            if (!await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false))
            {
                return PublishOutcome.RetryableFailure;
            }

            // Un cambio de pista / reproductor / portada sale al instante si queda hueco en
            // la ventana de Discord; el latido y el reanclaje de pausa respetan
            // MinUpdateIntervalMs. La espera usa un token aparte: si mientras tanto llega
            // una canción nueva, se abandona esta sin escribir nada en el pipe (nunca a
            // medias) y el bucle de publicación manda la última.
            using var slotCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                superseded);

            try
            {
                await WaitForSendSlotAsync(priority, slotCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                PlayCountDiag.Log(_log, $"discord.discarded reason=update-superseded priority={priority}");
                _log.Debug("Update discarded: a newer one arrived before it was sent.");
                return PublishOutcome.RetryableFailure;
            }

            // La actividad se construyó al leer SMTC. Si hubo espera, se desplazan los
            // timestamps absolutos para que el reloj de Discord coincida con el audio.
            ShiftTimestampsToNow(activity);

            try
            {
                var accepted = await SendActivityAsync(activity, cancellationToken).ConfigureAwait(false);
                RecordSend();

                if (accepted)
                {
                    return PublishOutcome.Accepted;
                }

                // Si el pipe se cerró mientras esperábamos el ack, es desconexión (reintentable).
                if (_client is not { IsConnected: true })
                {
                    await DropClientAsync().ConfigureAwait(false);
                    SetState(DiscordConnectionState.Disconnected);
                    ScheduleRetry();
                    return PublishOutcome.RetryableFailure;
                }

                _log.Warn("Discord rechazó la actividad; se reintentará con el siguiente cambio.");
                return PublishOutcome.Rejected;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"No se pudo actualizar la actividad de Discord: {ex.Message}");
                await DropClientAsync().ConfigureAwait(false);
                SetState(DiscordConnectionState.Disconnected);
                ScheduleRetry();
                return PublishOutcome.RetryableFailure;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn($"Error hablando con Discord: {ex.Message}");
            ScheduleRetry();
            return PublishOutcome.RetryableFailure;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Espera hasta que Discord acepte otra actualización: ventana deslizante de 20 s con
    /// 5 huecos. El contenido visible puede usar los cinco; el progreso y los envíos de
    /// fondo dejan siempre un par libres, así que un cambio de canción nunca se queda
    /// esperando detrás de una resincronización de la barra.
    /// </summary>
    private async Task WaitForSendSlotAsync(PublishPriority priority, CancellationToken cancellationToken)
    {
        var policy = PolicyFor(priority, _options.MinUpdateIntervalMs);
        var softLimit = Math.Clamp(_options.SoftSendLimitPerFiveSeconds, 0, MaxSendsPerWindow);

        while (true)
        {
            TimeSpan wait = TimeSpan.Zero;

            lock (_recentSends)
            {
                var now = DateTimeOffset.UtcNow;

                while (_recentSends.Count > 0 && now - _recentSends.Peek() >= SendWindow)
                {
                    _recentSends.Dequeue();
                }

                while (_recentSendsSoft.Count > 0 && now - _recentSendsSoft.Peek() >= SoftSendWindow)
                {
                    _recentSendsSoft.Dequeue();
                }

                if (_recentSends.Count >= policy.Limit)
                {
                    wait = _recentSends.Peek() + SendWindow - now;
                }

                if (policy.Gap > TimeSpan.Zero
                    && _lastSentAt != DateTimeOffset.MinValue
                    && now - _lastSentAt < policy.Gap)
                {
                    wait = Later(wait, policy.Gap - (now - _lastSentAt));
                }

                // El contenido visible (pista, portada, reproductor) no espera por el ritmo
                // suave: un cambio de canción debe salir ya. La barra y el latido sí, para
                // no gastar el cupo de Discord en microajustes.
                if (priority != PublishPriority.Content
                    && softLimit > 0
                    && _recentSendsSoft.Count >= softLimit)
                {
                    wait = Later(wait, _recentSendsSoft.Peek() + SoftSendWindow - now);
                }
            }

            if (wait <= TimeSpan.Zero)
            {
                return;
            }

            PlayCountDiag.Log(_log,
                $"discord.slot-wait priority={priority} waitMs={(int)Math.Ceiling(wait.TotalMilliseconds)}");

            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    private static TimeSpan Later(TimeSpan left, TimeSpan right) => left >= right ? left : right;

    /// <summary>Huecos de la ventana de Discord y separación mínima para un tipo de envío.</summary>
    internal readonly record struct SendPolicy(int Limit, TimeSpan Gap);

    /// <summary>
    /// Reparto del límite de Discord (5 actualizaciones / 20 s). El contenido usa los cinco
    /// huecos con un suelo de medio segundo; el progreso y el fondo reservan dos huecos
    /// para que un cambio de pista encuentre sitio al instante.
    /// </summary>
    internal static SendPolicy PolicyFor(PublishPriority priority, int minUpdateIntervalMs) => priority switch
    {
        PublishPriority.Content => new SendPolicy(
            MaxSendsPerWindow,
            TimeSpan.FromMilliseconds(500)),
        PublishPriority.Progress => new SendPolicy(
            Math.Max(1, MaxSendsPerWindow - 2),
            TimeSpan.FromMilliseconds(1500)),
        _ => new SendPolicy(
            Math.Max(1, MaxSendsPerWindow - 2),
            TimeSpan.FromMilliseconds(Math.Max(1000, minUpdateIntervalMs))),
    };

    /// <summary>
    /// Escribe la actividad con un límite de tiempo. Un pipe que Discord no vacía no puede
    /// dejar la presencia congelada para siempre: si vence, se trata como conexión rota.
    /// </summary>
    private async Task<bool> SendActivityAsync(DiscordActivity? activity, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SendTimeout);

        try
        {
            return await _client!.SetActivityAsync(activity, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Discord no respondió en {SendTimeout.TotalSeconds:0} s al enviar la actividad.");
        }
    }

    private void RecordSend()
    {
        _lastSentAt = DateTimeOffset.UtcNow;

        lock (_recentSends)
        {
            _recentSends.Enqueue(_lastSentAt);
            _recentSendsSoft.Enqueue(_lastSentAt);
        }
    }

    private static void ShiftTimestampsToNow(DiscordActivity activity)
    {
        // Los timestamps de una pista en reproducción son absolutos: Discord avanza el
        // reloj solo. Desplazarlos por el tiempo de espera dejaría la barra exactamente
        // ese tiempo por detrás del audio (el desfase al saltar canciones). Solo el
        // anclaje congelado de pausa necesita reenviarse relativo al momento del envío.
        if (!activity.FrozenTimestamps || activity.Timestamps is not { } timestamps)
        {
            return;
        }

        var drift = (long)(DateTimeOffset.UtcNow - activity.BuiltAt).TotalMilliseconds;
        if (drift <= 0)
        {
            return;
        }

        if (timestamps.Start is long start)
        {
            timestamps.Start = start + drift;
        }

        if (timestamps.End is long end)
        {
            timestamps.End = end + drift;
        }
    }

    private async Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_client is { IsConnected: true })
        {
            return true;
        }

        if (_client is not null)
        {
            await DropClientAsync().ConfigureAwait(false);
        }

        DateTimeOffset nextAttemptAt;
        lock (_retryGate)
        {
            nextAttemptAt = _nextAttemptAt;
        }
        if (DateTimeOffset.UtcNow < nextAttemptAt)
        {
            return false;
        }

        SetState(DiscordConnectionState.Connecting);

        var client = await DiscordIpcClient.ConnectAsync(
            _options.DiscordClientId,
            TimeSpan.FromSeconds(5),
            _log,
            cancellationToken).ConfigureAwait(false);

        if (client is null)
        {
            SetState(DiscordConnectionState.Disconnected);
            ScheduleRetry();
            _log.Debug($"Discord no disponible; reintento en {_backoff.TotalSeconds:0} s.");
            return false;
        }

        client.Closed += OnClientClosed;
        _client = client;
        lock (_retryGate)
        {
            _backoff = TimeSpan.FromSeconds(1);
            _nextAttemptAt = DateTimeOffset.MinValue;
        }
        SetState(DiscordConnectionState.Connected);
        _log.Info("Conectado a Discord (RPC por IPC).");
        return true;
    }

    private void ScheduleRetry()
    {
        lock (_retryGate)
        {
            _nextAttemptAt = DateTimeOffset.UtcNow + _backoff;
            // Tope de 10 s: tras reiniciarse Discord la presencia vuelve enseguida en lugar
            // de esperar hasta medio minuto con el estado de la canción anterior.
            _backoff = TimeSpan.FromSeconds(Math.Min(_backoff.TotalSeconds * 2, 10));
        }
    }

    private void OnClientClosed(DiscordIpcClient client)
    {
        if (!ReferenceEquals(client, _client))
        {
            return;
        }

        _log.Info("Discord cerró la conexión; se reintentará automáticamente.");
        SetState(DiscordConnectionState.Disconnected);
        lock (_retryGate)
        {
            _nextAttemptAt = DateTimeOffset.UtcNow;
            _backoff = TimeSpan.FromSeconds(1);
        }
    }

    private async Task DropClientAsync()
    {
        var client = _client;
        _client = null;

        if (client is null)
        {
            return;
        }

        client.Closed -= OnClientClosed;

        try
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    private void SetState(DiscordConnectionState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_client is { IsConnected: true })
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await _client.SetActivityAsync(null, timeout.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Closing the pipe clears the presence anyway.
        }

        await DropClientAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
