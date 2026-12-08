using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UniversalPresence.Configuration;
using UniversalPresence.Infrastructure;

namespace UniversalPresence.Media;

/// <summary>
/// Icono del reproductor (AUMID → asset público) resuelto una sola vez.
///
/// Extraer el icono enumera procesos y ventanas de Windows, y subirlo a un host público
/// tarda cientos de milisegundos. Hacerlo en cada vuelta del bucle (cada segundo) era una
/// de las razones por las que el cambio de reproductor tardaba en verse y por las que el
/// bucle se quedaba bloqueado. Ahora se extrae y se sube una sola vez, en segundo plano,
/// y a partir de ahí se reutiliza al instante; también entre reinicios, desde
/// %LOCALAPPDATA%\UniversalPresence\icons-cache.json.
///
/// El host (Litterbox) borra el archivo a las 72 h, así que la URL se revalida a las 24 h
/// y se renueva a las 60 h: nunca se publica una URL ya caducada.
/// </summary>
public sealed class ProgramIconAssetService
{
    private const string CacheVersion = "6";
    private static readonly TimeSpan NegativeTtl = TimeSpan.FromMinutes(10);

    private readonly AppOptions _options;
    private readonly ArtworkUploadService _upload;
    private readonly Log _log;
    private readonly string _cachePath;
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _revalidating = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _retryAfter = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _fileGate = new();

    public ProgramIconAssetService(
        AppOptions options,
        ArtworkUploadService upload,
        Log log)
    {
        _options = options;
        _upload = upload;
        _log = log;
        _cachePath = Path.Combine(AppOptions.LocalDataDirectory, "icons-cache.json");
        Load();
    }

    private readonly record struct Entry(string? Url, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

    /// <summary>
    /// URL pública del icono si ya se conoce (respuesta inmediata). Si no, arranca la
    /// extracción y la subida en segundo plano y devuelve null; cuando termina se llama a
    /// <paramref name="resolved"/> para que el motor republique la actividad con el icono.
    /// </summary>
    public string? GetOrRequest(string? appUserModelId, string? executablePath, Action? resolved)
    {
        var key = BuildKey(appUserModelId, executablePath);
        if (key is null)
        {
            return null;
        }

        return GetOrRequestCore(
            key,
            () => ExtractIconArtwork(appUserModelId, executablePath),
            resolved);
    }

    /// <summary>
    /// Igual que <see cref="GetOrRequest"/> pero para una imagen ya extraída (el icono del
    /// sitio que publica un navegador). La clave es el hash de la imagen, así que el mismo
    /// favicon se sube una sola vez aunque cambie la canción o el navegador.
    /// </summary>
    public string? GetOrRequestArtwork(string key, ArtworkInfo artwork, Action? resolved)
    {
        if (string.IsNullOrWhiteSpace(artwork.Hash))
        {
            return null;
        }

        return GetOrRequestCore("artwork|" + key.ToLowerInvariant(), () => artwork, resolved);
    }

    private string? GetOrRequestCore(string key, Func<ArtworkInfo?> factory, Action? resolved)
    {
        var now = DateTimeOffset.UtcNow;

        if (_entries.TryGetValue(key, out var entry) && entry.ExpiresAt > now)
        {
            if (string.IsNullOrWhiteSpace(entry.Url))
            {
                // Fallo reciente: se respeta el TTL negativo en vez de reintentar cada vuelta.
                return null;
            }

            var age = now - entry.CreatedAt;

            if (age < RemoteAssetPolicy.LifetimeFor(entry.Url))
            {
                var retryBlocked = _retryAfter.TryGetValue(key, out var retryAt) && retryAt > now;

                if (!retryBlocked)
                {
                    if (age >= RemoteAssetPolicy.MaxReuseAgeFor(entry.Url))
                    {
                        // Sigue siendo válida unas horas, pero se prepara otra sin dejar de
                        // mostrarla: si la subida falla, la vieja sigue en pie.
                        StartResolve(key, factory, resolved);
                    }
                    else if (age >= RemoteAssetPolicy.RevalidateAfter && !_upload.IsRevalidated(entry.Url!))
                    {
                        StartRevalidation(key, entry.Url!, factory, resolved);
                    }
                }

                return entry.Url;
            }

            // Más vieja que la vida real del archivo: ya no sirve.
            _entries.TryRemove(key, out _);
        }

        StartResolve(key, factory, resolved);
        return null;
    }

    private void StartResolve(string key, Func<ArtworkInfo?> factory, Action? resolved)
    {
        if (!_pending.TryAdd(key, 0))
        {
            return;
        }

        _ = Task.Run(() => ResolveAsync(key, factory, resolved));
    }

    private void StartRevalidation(
        string key,
        string url,
        Func<ArtworkInfo?> factory,
        Action? resolved)
    {
        if (!_revalidating.TryAdd(key, 0))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var alive = await _upload.IsUrlAliveAsync(url, CancellationToken.None).ConfigureAwait(false);
                _upload.MarkRevalidated(url);

                if (alive != false)
                {
                    // Sigue viva (o no se pudo comprobar): no se toca.
                    return;
                }

                _log.Info($"El icono del reproductor «{key}» ya no está en el host; se renueva.");
                _entries.TryRemove(key, out _);
                StartResolve(key, factory, resolved);
            }
            catch (Exception ex)
            {
                _log.Debug($"No se pudo revalidar el icono de «{key}»: {ex.Message}");
            }
            finally
            {
                _revalidating.TryRemove(key, out _);
            }
        });
    }

    private async Task ResolveAsync(string key, Func<ArtworkInfo?> factory, Action? resolved)
    {
        _entries.TryGetValue(key, out var previous);

        try
        {
            // La extracción bloquea (enumera procesos y usa GDI) y la subida espera a la
            // red: fuera del hilo del bucle.
            var artwork = await Task.Run(factory).ConfigureAwait(false);

            if (artwork is null)
            {
                Fail(key, previous, "no se encontró una imagen para el icono");
                return;
            }

            // Sin force: si esa misma imagen ya se subió (el icono de un reproductor casi
            // nunca cambia), se reutiliza su URL mientras siga viva. Forzar la subida dejaba
            // el icono sin mostrar cada vez que el host no respondía.
            var url = await _upload
                .UploadAsync(artwork, CancellationToken.None)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url))
            {
                Fail(key, previous, "el host no devolvió una URL");
                return;
            }

            // Discord hace proxy automáticamente de las URLs HTTPS públicas en el RPC de
            // escritorio, así que se envía la URL cruda (Litterbox). La conversión a mp:
            // no renderizaba en el cliente y el icono no aparecía, así que se omite.
            _retryAfter.TryRemove(key, out _);
            Remember(key, url, DateTimeOffset.UtcNow + RemoteAssetPolicy.EntryTtl);
            _log.Info($"Icono listo: {artwork.FilePath} → {url}");
            resolved?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Debug($"No se pudo preparar el icono del reproductor: {ex.Message}");
            Fail(key, previous, ex.Message);
        }
        finally
        {
            _pending.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Icono del ejecutable como imagen subible. Se extrae una sola vez por proceso: la
    /// llamada bloquea y la caché de <see cref="PlayerIdentityResolver"/> evita repetirlo.
    /// </summary>
    private static ArtworkInfo? ExtractIconArtwork(string? appUserModelId, string? executablePath)
    {
        var iconPath = PlayerIdentityResolver.GetProgramIconPath(appUserModelId, executablePath);

        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return null;
        }

        var file = new FileInfo(iconPath);
        if (!file.Exists || file.Length == 0)
        {
            return null;
        }

        return new ArtworkInfo(
            file.FullName,
            file.Name,
            "image/png",
            StableHash($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}"),
            (int)file.Length);
    }

    /// <summary>
    /// Un fallo no debe tirar una URL que todavía puede servir: si la anterior sigue viva
    /// se conserva y solo se pospone el reintento.
    /// </summary>
    private void Fail(string key, Entry previous, string reason)
    {
        var now = DateTimeOffset.UtcNow;
        _retryAfter[key] = now + NegativeTtl;

        if (previous.Url is { Length: > 0 } && previous.CreatedAt + RemoteAssetPolicy.LifetimeFor(previous.Url) > now)
        {
            _log.Debug($"Se mantiene el icono anterior de «{key}»: {reason}.");
            _entries[key] = previous;
            return;
        }

        _log.Debug($"Sin icono para «{key}»: {reason}.");
        Remember(key, null, now + NegativeTtl);
    }

    /// <summary>
    /// Descarta los fallos cacheados (por ejemplo, un icono que no se pudo convertir porque
    /// aún no había token) para que se reintenten en la siguiente vuelta del motor.
    /// </summary>
    public void InvalidateFailures()
    {
        foreach (var pair in _entries)
        {
            if (string.IsNullOrWhiteSpace(pair.Value.Url) || pair.Value.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _entries.TryRemove(pair.Key, out _);
                _retryAfter.TryRemove(pair.Key, out _);
            }
        }
    }

    private void Remember(string key, string? url, DateTimeOffset expiresAt)
    {
        _entries[key] = new Entry(url, DateTimeOffset.UtcNow, expiresAt);

        if (url is not null)
        {
            lock (_fileGate)
            {
                Save();
            }
        }
    }

    private static string? BuildKey(string? appUserModelId, string? executablePath)
    {
        var aumid = (appUserModelId ?? string.Empty).Trim();
        var executable = (executablePath ?? string.Empty).Trim();

        if (aumid.Length == 0 && executable.Length == 0)
        {
            return null;
        }

        return (aumid.Length > 0 ? aumid : executable).ToLowerInvariant();
    }

    private static string StableHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16].ToLowerInvariant();

    private void Save()
    {
        try
        {
            // Las URL pertenecen a una aplicación de Discord concreta y la caché solo se
            // vuelve a cargar si ese id coincide. En modo --dry-run el id va vacío: guardar
            // entonces dejaría el archivo con ClientId "" y la app normal lo rechazaría al
            // arrancar, volviendo a extraer y subir cada icono (y perdiéndolo si la subida
            // falla). Sin id no se toca el archivo.
            var clientId = _options.DiscordClientId.Trim();
            if (clientId.Length == 0)
            {
                return;
            }

            var directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var now = DateTimeOffset.UtcNow;
            var entries = new Dictionary<string, SavedEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _entries)
            {
                if (!string.IsNullOrWhiteSpace(pair.Value.Url) && pair.Value.ExpiresAt > now)
                {
                    entries[pair.Key] = new SavedEntry
                    {
                        Url = pair.Value.Url,
                        CreatedAt = pair.Value.CreatedAt,
                    };
                }
            }

            var payload = new CacheFile
            {
                Version = CacheVersion,
                ClientId = clientId,
                SavedAt = now,
                Entries = entries,
            };

            // Atómica: un cierre forzado a mitad de guardado dejaría el JSON truncado y
            // se perderían todas las URLs de iconos ya subidas.
            AtomicFile.WriteAllText(_cachePath, JsonSerializer.Serialize(payload));
        }
        catch (Exception ex)
        {
            _log.Debug($"No se pudo guardar la caché de iconos: {ex.Message}");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return;
            }

            var payload = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(_cachePath));
            if (payload is null || !string.Equals(payload.Version, CacheVersion, StringComparison.Ordinal))
            {
                return;
            }

            // Las URLs pertenecen a la aplicación de Discord con la que se generaron.
            if (!string.Equals(payload.ClientId ?? string.Empty, _options.DiscordClientId, StringComparison.Ordinal))
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var pair in payload.Entries ?? new Dictionary<string, SavedEntry>())
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value.Url))
                {
                    continue;
                }

                var expiresAt = pair.Value.CreatedAt + RemoteAssetPolicy.EntryTtl;
                if (expiresAt <= now)
                {
                    continue;
                }

                _entries[pair.Key] = new Entry(pair.Value.Url, pair.Value.CreatedAt, expiresAt);
            }

            _log.Debug($"Caché de iconos cargada: {_entries.Count} reproductor(es).");
        }
        catch (Exception ex)
        {
            _log.Debug($"No se pudo leer la caché de iconos: {ex.Message}");
        }
    }

    private sealed class CacheFile
    {
        public string? Version { get; set; }

        public string? ClientId { get; set; }

        public DateTimeOffset SavedAt { get; set; }

        public Dictionary<string, SavedEntry>? Entries { get; set; }
    }

    private sealed class SavedEntry
    {
        public string? Url { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }
}
