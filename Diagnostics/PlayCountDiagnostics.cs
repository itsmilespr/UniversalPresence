using UniversalPresence.Infrastructure;
using UniversalPresence.Media;

namespace UniversalPresence.Diagnostics;

/// <summary>
/// Diagnóstico opcional del contador ×N hasta Discord. Se activa con la variable de
/// entorno <c>UNIVERSAL_PRESENCE_PLAYCOUNT_DIAG=1</c> y está desactivado por defecto.
/// Solo registra datos técnicos: nunca títulos, artistas, álbumes, rutas, URLs, tokens
/// ni datos personales.
/// </summary>
internal static class PlayCountDiag
{
    internal const string EnvironmentVariable = "UNIVERSAL_PRESENCE_PLAYCOUNT_DIAG";

    internal const string Prefix = "[PLAYCOUNT] ";

    private static readonly bool EnabledFlag = ReadEnabled();

    /// <summary>True solo si la variable de entorno está activada en el proceso.</summary>
    internal static bool IsEnabled => EnabledFlag;

    private static bool ReadEnabled()
    {
        var value = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return string.Equals(value, "1", StringComparison.Ordinal)
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    internal static void Log(Log? log, bool enabled, string message)
    {
        if (!enabled || log is null)
        {
            return;
        }

        log.Info(Prefix + message);
    }

    internal static void Log(Log? log, string message) => Log(log, EnabledFlag, message);

    internal static string Position(TimeSpan? value) =>
        value is { } span ? $"{span.TotalSeconds:0.00}s" : "none";

    internal static string State(PlaybackState? value) => value?.ToString() ?? "none";

    internal static string SnapshotStatus(MediaSnapshot? snapshot) => State(snapshot?.Status);

    internal static string SnapshotAumid(MediaSnapshot? snapshot) => snapshot?.AppUserModelId ?? "none";
}
