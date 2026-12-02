using System.Collections.Concurrent;

namespace UniversalPresence.Media;

/// <summary>Un reproductor que Windows ha notificado durante esta ejecución.</summary>
public sealed record DetectedPlayer(string Aumid, string Name, DateTimeOffset SeenAt)
{
    /// <summary>True cuando la entrada de la lista negra nombra a este reproductor.</summary>
    public bool Matches(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var value = token.Trim();
        return Aumid.Contains(value, StringComparison.OrdinalIgnoreCase)
            || Name.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Aumid : Name;
}

/// <summary>
/// Última lista de reproductores vistos, para que Ajustes pueda enseñarlos sin reiniciar.
/// Se guarda en memoria a propósito: describe la sesión, no la configuración del usuario.
/// </summary>
public static class DetectedPlayerRegistry
{
    private const int Limit = 40;

    private static readonly ConcurrentDictionary<string, DetectedPlayer> Seen =
        new(StringComparer.OrdinalIgnoreCase);

    public static void Record(string aumid, string name)
    {
        if (string.IsNullOrWhiteSpace(aumid) && string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var key = string.IsNullOrWhiteSpace(aumid) ? name : aumid;
        var display = string.IsNullOrWhiteSpace(name) ? aumid : name;

        // Se llama en cada vuelta del bucle: sin cambio real no se asigna nada.
        if (Seen.TryGetValue(key, out var existing)
            && string.Equals(existing.Name, display, StringComparison.Ordinal))
        {
            return;
        }

        if (Seen.Count >= Limit && !Seen.ContainsKey(key))
        {
            return;
        }

        Seen[key] = new DetectedPlayer(aumid ?? string.Empty, display, DateTimeOffset.Now);
    }

    public static IReadOnlyList<DetectedPlayer> Snapshot() =>
        Seen.Values
            .OrderBy(player => player.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
