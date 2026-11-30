using System.Text.RegularExpressions;
using UniversalPresence.Infrastructure;

namespace UniversalPresence.Media;

/// <summary>
/// Limpia los metadatos que los navegadores publican por SMTC. YouTube y sitios similares
/// entregan el título como «Artista - Canción (Official Video)» y el artista como el canal
/// («...VEVO», «... - Topic»), que no sirve para buscar la portada ni para la línea de
/// artista. La normalización es conservadora: solo se toca lo que tiene forma reconocible.
/// </summary>
internal static class BrowserMetadataParser
{
    private static readonly Regex NoiseSuffix = new(
        @"\s*[\(\[\{]\s*(?:official\s*(?:music\s*)?video|official\s*audio|official\s*lyric\s*video|lyric(?:s)?\s*video|lyrics?|audio|video|visuali[sz]er|m\s*/?\s*v|mv|hd|hq|4k|8k|remaster(?:ed)?(?:\s*\d{4})?)\s*[\)\]\}]\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TitleSeparator = new(
        @"\s+[-–—]\s+",
        RegexOptions.Compiled);

    /// <summary>
    /// Devuelve el título y el artista ya limpios. Nunca inventa un artista: si el título no
    /// tiene la forma «Artista - Canción», solo se quitan los sufijos promocionales.
    /// </summary>
    internal static (string Title, string Artist) Parse(string title, string artist, string? playerName)
    {
        title = CleanNoise(title);
        artist = CleanArtist(artist);

        if (string.IsNullOrWhiteSpace(title))
        {
            return (title, artist);
        }

        var parts = TitleSeparator.Split(title, 2);
        if (parts.Length != 2)
        {
            return (title, artist);
        }

        var left = CleanNoise(parts[0]).Trim();
        var right = CleanNoise(parts[1]).Trim();

        if (!LooksLikeArtist(left) || right.Length == 0)
        {
            return (title, artist);
        }

        // «Artista - Canción»: se adopta el lado izquierdo cuando el artista reportado es el
        // canal o el propio navegador. Si ya había un artista real, solo se quita el prefijo
        // repetido; así no se rompe un título que casualmente lleva « - ».
        var artistIsChannel = string.IsNullOrWhiteSpace(artist)
            || IsChannelName(artist)
            || string.Equals(artist, playerName?.Trim(), StringComparison.OrdinalIgnoreCase);

        if (artistIsChannel)
        {
            return (right, left);
        }

        if (string.Equals(TextMatch.Normalize(left), TextMatch.Normalize(artist), StringComparison.Ordinal))
        {
            return (right, artist);
        }

        return (title, artist);
    }

    private static string CleanNoise(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return (value ?? string.Empty).Trim();
        }

        var cleaned = value.Trim();

        // Algunos títulos encadenan varios sufijos: «Song (Official Video) [HD]».
        for (var i = 0; i < 3; i++)
        {
            var next = NoiseSuffix.Replace(cleaned, string.Empty).Trim();
            if (string.Equals(next, cleaned, StringComparison.Ordinal))
            {
                break;
            }

            cleaned = next;
        }

        return cleaned;
    }

    private static string CleanArtist(string value)
    {
        var artist = (value ?? string.Empty).Trim();

        if (artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
        {
            artist = artist[..^" - Topic".Length].Trim();
        }

        if (artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase) && artist.Length > 4)
        {
            artist = artist[..^4].TrimEnd('-', ' ');
        }

        return artist;
    }

    private static bool IsChannelName(string artist) =>
        artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase)
        || artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("YouTube", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("YouTube Music", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("SoundCloud", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("Vimeo", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("Dailymotion", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeArtist(string value)
    {
        if (value.Length is < 1 or > 60 || !value.Any(char.IsLetter))
        {
            return false;
        }

        // «24kGoldn» sí es un artista; «2024» o «4K» no.
        if (value.All(character => char.IsDigit(character) || char.IsWhiteSpace(character)))
        {
            return false;
        }

        // Evita tomar «Part 2», «Chapter 3»… como artista.
        var lower = value.ToLowerInvariant();
        return lower is not ("part" or "pt" or "chapter" or "episode" or "vol" or "volume");
    }
}
