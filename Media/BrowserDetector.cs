using System.Collections.Concurrent;

namespace UniversalPresence.Media;

/// <summary>
/// Decide si una sesión SMTC viene de un navegador. En lugar de mantener una lista de
/// marcas (que hay que ampliar cada vez que aparece un derivado nuevo), se reconocen los
/// dos motores que publican sesiones de medios en Windows por los archivos que todos sus
/// derivados comparten: Chromium (Chrome, Edge, Brave, Opera, Vivaldi, Whale, Arc…) y
/// Gecko (Firefox, Waterfox, LibreWolf, Floorp, Zen, Pale Moon…). El nombre del proceso
/// solo se usa como último recurso, cuando Windows no da la ruta del ejecutable.
///
/// El resultado se cachea por ejecutable: el motor de una aplicación no cambia en caliente
/// y la detección toca el disco, así que no puede repetirse en cada vuelta del bucle.
/// </summary>
internal static class BrowserDetector
{
    private static readonly ConcurrentDictionary<string, bool> Cache = new(StringComparer.OrdinalIgnoreCase);

    // Nombres de motor (no de producto): aparecen en el AUMID o el ejecutable de cualquier
    // derivado. Es el camino barato y solo se usa cuando no hay ruta del ejecutable.
    private static readonly string[] EngineTokens =
    {
        "chromium", "chrome", "msedge", "firefox", "gecko", "mozilla", "webkit", "browser",
    };

    internal static bool IsBrowser(string? aumid, PlayerIdentity identity)
    {
        if (!string.IsNullOrWhiteSpace(identity.ExecutablePath))
        {
            var key = identity.ExecutablePath!;
            return Cache.GetOrAdd(key, _ => FromExecutable(key));
        }

        // Sin ejecutable: se mira el texto que Windows sí publica.
        var haystack = $"{aumid} {identity.Name} {identity.FileName}".ToLowerInvariant();
        return EngineTokens.Any(token => haystack.Contains(token, StringComparison.Ordinal));
    }

    private static bool FromExecutable(string executablePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(executablePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return FromName(executablePath);
            }

            // Gecko: todos los derivados (y Thunderbird) llevan xul.dll.
            if (File.Exists(Path.Combine(directory, "xul.dll")))
            {
                return true;
            }

            return IsChromiumDirectory(directory) || FromName(executablePath);
        }
        catch
        {
            return FromName(executablePath);
        }
    }

    /// <summary>
    /// Chromium deja sus paquetes de recursos junto al ejecutable. Una app Electron también
    /// los lleva, así que se descarta cuando hay <c>resources\app.asar</c> (Discord, Slack,
    /// TIDAL de escritorio…): esas no son navegadores aunque compartan motor.
    /// </summary>
    private static bool IsChromiumDirectory(string directory)
    {
        try
        {
            if (File.Exists(Path.Combine(directory, "resources", "app.asar")))
            {
                return false;
            }

            if (File.Exists(Path.Combine(directory, "chrome_100_percent.pak")))
            {
                return true;
            }

            // El nombre del paquete cambia con la marca (msedge_, brave_, opera_…).
            if (Directory.EnumerateFiles(directory, "*_100_percent.pak").Any())
            {
                return true;
            }

            // Algunos derivados renombran todos los paquetes: la pareja resources.pak +
            // icudtl.dat está en cualquier navegador Chromium y no en apps Flutter
            // (su icudtl.dat vive en la subcarpeta data) ni en apps .NET nativas.
            return File.Exists(Path.Combine(directory, "resources.pak"))
                && File.Exists(Path.Combine(directory, "icudtl.dat"));
        }
        catch
        {
            return false;
        }
    }

    private static bool FromName(string pathOrName)
    {
        var value = Path.GetFileNameWithoutExtension(pathOrName).ToLowerInvariant();
        return value.Length > 0
            && EngineTokens.Any(token => value.Contains(token, StringComparison.Ordinal));
    }
}
