using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using UniversalPresence.Infrastructure;

namespace UniversalPresence.Discord;

/// <summary>
/// Minimal, dependency-free Discord RPC client speaking the IPC protocol directly:
/// 8 byte frame header (opcode + length, little endian) followed by UTF-8 JSON.
///
/// Ops: 0 handshake, 1 frame, 2 close, 3 ping, 4 pong.
/// </summary>
public sealed class DiscordIpcClient : IAsyncDisposable
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;
    private const int OpClose = 2;
    private const int OpPing = 3;
    private const int OpPong = 4;
    private const int MaxFrameBytes = 16 * 1024 * 1024;

    /// <summary>
    /// Plazo para la respuesta de Discord a un SET_ACTIVITY. En local llega en milisegundos;
    /// el margen existe para no frenar la publicación cuando el cliente no contesta.
    /// </summary>
    private static readonly TimeSpan AckTimeout = TimeSpan.FromMilliseconds(800);

    /// <summary>Confirmaciones pendientes, por <c>nonce</c>.</summary>
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingAcks = new();

    private readonly NamedPipeClientStream _pipe;
    private readonly Log _log;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task? _reader;
    private int _closedRaised;
    private volatile bool _connected;
    private int _nonce;
    private bool _disposed;

    private DiscordIpcClient(NamedPipeClientStream pipe, Log log)
    {
        _pipe = pipe;
        _log = log;
    }

    public bool IsConnected => _connected;

    /// <summary>Raised once when the pipe breaks (Discord closed / restarted).</summary>
    public event Action<DiscordIpcClient>? Closed;

    /// <summary>
    /// Connects to the first available Discord IPC pipe (discord-ipc-0 .. discord-ipc-9).
    /// UNIVERSAL_PRESENCE_IPC_PIPE forces a single pipe name; it exists so the protocol
    /// can be exercised against a stub server without a Discord application id.
    /// </summary>
    public static async Task<DiscordIpcClient?> ConnectAsync(
        string clientId,
        TimeSpan readyTimeout,
        Log log,
        CancellationToken cancellationToken)
    {
        var forcedPipe = Environment.GetEnvironmentVariable("UNIVERSAL_PRESENCE_IPC_PIPE");

        if (!string.IsNullOrWhiteSpace(forcedPipe))
        {
            log.Debug($"Usando pipe IPC forzado: {forcedPipe.Trim()}");
            return await TryConnectAsync(forcedPipe.Trim(), clientId, readyTimeout, log, cancellationToken)
                .ConfigureAwait(false);
        }

        // Con Discord cerrado no existe ningún pipe: sin esta lista se probaban diez nombres
        // con 250 ms de espera cada uno y el servicio quedaba bloqueado 2,5 s (con el hueco
        // del límite de Discord ya tomado) en cada intento de reconexión.
        foreach (var pipeName in DiscordPipeNames())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var client = await TryConnectAsync(pipeName, clientId, readyTimeout, log, cancellationToken)
                .ConfigureAwait(false);

            if (client is not null)
            {
                return client;
            }
        }

        return null;
    }

    /// <summary>
    /// Nombres de pipe de Discord que existen ahora mismo (discord-ipc-0 .. 9). Si la lista
    /// del sistema no se puede leer se prueban los diez de siempre.
    /// </summary>
    private static IReadOnlyList<string> DiscordPipeNames()
    {
        var fallback = Enumerable.Range(0, 10).Select(index => $"discord-ipc-{index}").ToArray();

        try
        {
            var all = Directory.GetFiles(@"\\.\pipe\");

            // Un listado vacío no es «Discord cerrado», es que no se pudo leer: se reintenta
            // con los nombres conocidos para no romper la conexión.
            if (all.Length == 0)
            {
                return fallback;
            }

            return all
                .Select(Path.GetFileName)
                .Where(name => name is not null
                    && name.StartsWith("discord-ipc-", StringComparison.OrdinalIgnoreCase))
                .Select(name => name!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return fallback;
        }
    }

    private static async Task<DiscordIpcClient?> TryConnectAsync(
        string pipeName,
        string clientId,
        TimeSpan readyTimeout,
        Log log,
        CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        try
        {
            await pipe.ConnectAsync(250, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            pipe.Dispose();
            return null;
        }

        var client = new DiscordIpcClient(pipe, log);
        client._reader = Task.Run(client.ReaderLoopAsync, CancellationToken.None);

        try
        {
            await client.SendFrameAsync(
                OpHandshake,
                new JsonObject { ["v"] = 1, ["client_id"] = clientId },
                cancellationToken).ConfigureAwait(false);

            var ready = client._ready.Task;

            // El temporizador de la carrera se cancela al terminar: sin esto quedaba vivo
            // hasta su vencimiento en cada intento de conexión.
            using var readyTimeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var completed = await Task.WhenAny(ready, Task.Delay(readyTimeout, readyTimeoutSource.Token))
                .ConfigureAwait(false);
            readyTimeoutSource.Cancel();

            if (completed == ready && ready.Result)
            {
                log.Debug($"Discord IPC conectado en {pipeName}.");
                return client;
            }

            log.Debug($"Discord did not accept the handshake on {pipeName}.");
        }
        catch (Exception ex)
        {
            log.Debug($"Fallo el handshake de Discord en {pipeName}: {ex.Message}");
        }

        await client.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Envía la actividad y espera la respuesta de Discord para ese <c>nonce</c>. Devuelve
    /// false solo cuando Discord contesta con un error (payload inválido, URL no admitida…):
    /// la escritura salió bien, así que la conexión se mantiene. Si Discord no contesta en el
    /// plazo se da por aceptada, porque hay versiones que no envían confirmación.
    /// </summary>
    public async Task<bool> SetActivityAsync(DiscordActivity? activity, CancellationToken cancellationToken)
    {
        var args = new JsonObject
        {
            ["pid"] = Environment.ProcessId,
        };

        if (activity is not null)
        {
            args["activity"] = JsonSerializer.SerializeToNode(activity, DiscordJson.Options);
        }

        var nonce = $"up-{Interlocked.Increment(ref _nonce)}";

        var frame = new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = args,
            ["nonce"] = nonce,
        };

        var ack = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingAcks[nonce] = ack;

        try
        {
            await SendFrameAsync(OpFrame, frame, cancellationToken).ConfigureAwait(false);

            // El temporizador se cancela al terminar: sin esto quedaba vivo hasta su
            // vencimiento en cada envío.
            using var ackTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var finished = await Task.WhenAny(ack.Task, Task.Delay(AckTimeout, ackTimeout.Token))
                .ConfigureAwait(false);
            ackTimeout.Cancel();

            // Si venció la cancelación externa (cierre de app o SendTimeout), nunca se da por
            // aceptada la actividad: el servicio debe enterarse y reconectar si hace falta.
            cancellationToken.ThrowIfCancellationRequested();

            return finished != ack.Task || ack.Task.Result;
        }
        finally
        {
            _pendingAcks.TryRemove(nonce, out _);
        }
    }

    private async Task ReaderLoopAsync()
    {
        var header = new byte[8];

        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await ReadExactlyAsync(header, _cts.Token).ConfigureAwait(false);

                var op = BinaryPrimitives.ReadInt32LittleEndian(header);
                var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));

                if (length < 0 || length > MaxFrameBytes)
                {
                    throw new InvalidDataException($"Invalid Discord IPC frame ({length} bytes).");
                }

                var payload = length == 0 ? Array.Empty<byte>() : new byte[length];
                if (length > 0)
                {
                    await ReadExactlyAsync(payload, _cts.Token).ConfigureAwait(false);
                }

                await HandleFrameAsync(op, payload).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested)
            {
                _log.Debug($"IPC connection with Discord ended: {ex.Message}");
            }
        }
        finally
        {
            _connected = false;
            _ready.TrySetResult(false);

            // Ninguna confirmación va a llegar: los envíos en espera se dan por fallidos.
            foreach (var pending in _pendingAcks)
            {
                pending.Value.TrySetResult(false);
            }

            _pendingAcks.Clear();

            if (!_cts.IsCancellationRequested && Interlocked.Exchange(ref _closedRaised, 1) == 0)
            {
                Closed?.Invoke(this);
            }
        }
    }

    private async Task HandleFrameAsync(int op, byte[] payload)
    {
        switch (op)
        {
            case OpPing:
                await SendFrameAsync(OpPong, payload, _cts.Token).ConfigureAwait(false);
                return;

            case OpClose:
                throw new IOException("Discord closed the IPC connection.");

            case OpFrame:
                break;

            default:
                return;
        }

        if (payload.Length == 0)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;

            var command = root.TryGetProperty("cmd", out var cmd) && cmd.ValueKind == JsonValueKind.String
                ? cmd.GetString()
                : null;

            var nonce = root.TryGetProperty("nonce", out var nonceElement)
                && nonceElement.ValueKind == JsonValueKind.String
                ? nonceElement.GetString()
                : null;

            if (!root.TryGetProperty("evt", out var evt)
                || evt.ValueKind != JsonValueKind.String
                || evt.GetString() is null)
            {
                // Discord acknowledges accepted commands without an event name.
                if (string.Equals(command, "SET_ACTIVITY", StringComparison.Ordinal))
                {
                    // Algunos rechazos llegan como respuesta con código en `data` sin evt=ERROR.
                    if (root.TryGetProperty("data", out var data)
                        && data.ValueKind == JsonValueKind.Object
                        && data.TryGetProperty("code", out var code)
                        && code.ValueKind == JsonValueKind.Number)
                    {
                        var message = data.TryGetProperty("message", out var msg)
                            && msg.ValueKind == JsonValueKind.String
                            ? msg.GetString()
                            : "";
                        _log.Warn($"Discord rechazó la actividad (código {code.GetInt32()}): {message}");
                        CompleteAck(nonce, false);
                    }
                    else
                    {
                        _log.Debug("Discord confirmed SET_ACTIVITY (activity accepted).");
                        CompleteAck(nonce, true);
                    }
                }

                return;
            }

            switch (evt.GetString())
            {
                case "READY":
                    _connected = true;
                    _ready.TrySetResult(true);
                    break;

                case "ERROR":
                    _log.Warn($"Discord devolvió un error: {root.GetRawText()}");
                    _ready.TrySetResult(false);
                    CompleteAck(nonce, false);
                    break;
            }
        }
        catch (JsonException ex)
        {
            _log.Debug($"Respuesta IPC de Discord no interpretable: {ex.Message}");
        }
    }

    /// <summary>Resuelve la espera del envío cuyo <c>nonce</c> acaba de contestar Discord.</summary>
    private void CompleteAck(string? nonce, bool accepted)
    {
        if (nonce is null)
        {
            return;
        }

        if (_pendingAcks.TryRemove(nonce, out var ack))
        {
            ack.TrySetResult(accepted);
        }
    }

    private async Task SendFrameAsync(int op, JsonNode payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload, DiscordJson.Options);
        await SendFrameAsync(op, json, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendFrameAsync(int op, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, op);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), payload.Length);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _pipe.WriteAsync(header, cancellationToken).ConfigureAwait(false);

            if (payload.Length > 0)
            {
                await _pipe.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            }

            await _pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadExactlyAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;

        while (offset < buffer.Length)
        {
            var read = await _pipe.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Discord closed the IPC pipe.");
            }

            offset += read;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _cts.Cancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            _pipe.Dispose();
        }
        catch
        {
            // ignore
        }

        if (_reader is not null)
        {
            try
            {
                await _reader.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }

        _cts.Dispose();
        _writeLock.Dispose();
    }
}
