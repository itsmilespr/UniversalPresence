namespace UniversalPresence.Media;

public enum PlaybackState
{
    Closed = 0,
    Stopped = 1,
    Paused = 2,
    Playing = 3,
}

/// <summary>Foto inmutable de una sesión SMTC en un instante.</summary>
public sealed record MediaSnapshot
{
    /// <summary>AppUserModelId tal cual lo publica Windows. Nunca se usa para filtrar.</summary>
    public string AppUserModelId { get; init; } = "";

    /// <summary>Nombre legible del reproductor (proceso, app registrada o el propio AUMID).</summary>
    public string PlayerName { get; init; } = "";

    /// <summary>Ruta del ejecutable, cuando se pudo resolver.</summary>
    public string? PlayerExecutable { get; init; }

    /// <summary>Cómo se obtuvo el nombre: override | appinfo | process | aumid | empty.</summary>
    public string PlayerNameSource { get; init; } = "";

    public string Title { get; init; } = "";

    public string Artist { get; init; } = "";

    /// <summary>
    /// Lista completa de artistas para mostrar cuando el reproductor solo entrega el
    /// principal (por ejemplo, Spotify con artistas invitados). Vacío significa que
    /// <see cref="Artist"/> ya es la lista completa.
    /// </summary>
    public string ArtistDisplay { get; init; } = "";

    public string Album { get; init; } = "";

    public string AlbumArtist { get; init; } = "";

    public TimeSpan Position { get; init; }

    public TimeSpan Duration { get; init; }

    public PlaybackState Status { get; init; }

    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset SourceUpdatedAt { get; init; }

    public bool IsCurrentSession { get; init; }

    public ArtworkInfo? Artwork { get; init; }

    /// <summary>URL pública de la carátula (subida desde SMTC o encontrada en el catálogo).</summary>
    public string? PublicArtworkUrl { get; init; }

    /// <summary>Public HTTPS URL of the program's icon (uploaded cover).</summary>
    public string? ProgramIconUrl { get; init; }

    /// <summary>
    /// Icono del sitio que publica un navegador en la miniatura SMTC, ya extraído a disco.
    /// Solo se rellena cuando la miniatura no es una portada real y el usuario eligió usar
    /// el icono de la web como icono pequeño.
    /// </summary>
    public ArtworkInfo? SiteIcon { get; init; }

    /// <summary>Cómo se eligió la carátula: smtc, browser-ignored, browser-real, tiktok, override o none.</summary>
    public string ArtworkDecision { get; init; } = "unknown";

    /// <summary>
    /// True cuando la sesión viene de una app de podcasts. Esos episodios no están en los
    /// catálogos de música, así que se usa la imagen del reproductor y no se busca portada.
    /// </summary>
    public bool IsPodcast { get; init; }

    /// <summary>
    /// True cuando la sesión viene de un navegador. Sus títulos y artistas se normalizan
    /// («Artista - Canción (Official Video)») antes de buscar la portada.
    /// </summary>
    public bool IsBrowser { get; init; }

    /// <summary>Consecutive play count for this track (1 on first play, increments on repeat).</summary>
    public int PlayCount { get; init; } = 1;

    public bool IsActive => Status is PlaybackState.Playing or PlaybackState.Paused;

    /// <summary>Artista que debe mostrarse: la lista completa si se conoce, si no el de SMTC.</summary>
    public string DisplayArtist => string.IsNullOrWhiteSpace(ArtistDisplay) ? Artist : ArtistDisplay;

    /// <summary>Stable key for activity de-duplication (position is intentionally excluded).</summary>
    public string ActivityKey => string.Join(
        '|',
        AppUserModelId,
        PlayerName,
        Title,
        Artist,
        Album,
        Status.ToString(),
        (long)Duration.TotalSeconds);

    public string TrackSummary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Title))
            {
                return PlayerName;
            }

            return string.IsNullOrWhiteSpace(DisplayArtist) ? Title : $"{Title} — {DisplayArtist}";
        }
    }
}

public sealed record ArtworkInfo(string FilePath, string FileName, string ContentType, string Hash, int ByteCount);
