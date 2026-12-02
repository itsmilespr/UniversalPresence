namespace UniversalPresence.Infrastructure;

/// <summary>
/// Caducidad de las imágenes que la app sube a Litterbox.
///
/// Litterbox borra el archivo a las 72 h, así que una URL no puede reutilizarse para
/// siempre: si se guarda durante días, la portada y el icono del reproductor se rompen sin
/// que nada los sustituya. Estas constantes fijan una vida útil conservadora y el momento
/// de revalidar antes de seguir usando una URL.
/// </summary>
public static class RemoteAssetPolicy
{
    /// <summary>Vida real del archivo en el host (72 h en Litterbox).</summary>
    public static readonly TimeSpan HostLifetime = TimeSpan.FromHours(72);

    /// <summary>A partir de esta edad se comprueba la URL con un GET de un byte antes de confiar en ella.</summary>
    public static readonly TimeSpan RevalidateAfter = TimeSpan.FromHours(24);

    /// <summary>Una URL más antigua no se usa: se sube una nueva antes de que caduque.</summary>
    public static readonly TimeSpan MaxReuseAge = TimeSpan.FromHours(60);

    /// <summary>
    /// TTL de la entrada en disco. Es largo para que una URL permanente (proxy propio o
    /// Imgur) no se vuelva a subir cada pocos días. Las URLs de Litterbox caducan antes por
    /// <see cref="MaxReuseAgeFor(string?)"/>, no por este TTL.
    /// </summary>
    public static TimeSpan EntryTtl => TimeSpan.FromDays(30);

    /// <summary>
    /// Litterbox borra el archivo a las 72 h. Imgur y los hosts propios (modo proxy) no
    /// caducan, así que sus URLs no se renuevan por tiempo: solo si la revalidación
    /// demuestra que el archivo ya no existe.
    /// </summary>
    public static bool IsExpiringHost(string? url) =>
        url is not null
        && url.Contains("litterbox.catbox.moe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Vida estimada de la URL según el host que la sirvió.</summary>
    public static TimeSpan LifetimeFor(string? url) =>
        IsExpiringHost(url) ? HostLifetime : TimeSpan.FromDays(365);

    /// <summary>Edad máxima antes de subir otra imagen y empezar a usar la nueva.</summary>
    public static TimeSpan MaxReuseAgeFor(string? url) =>
        IsExpiringHost(url) ? MaxReuseAge : TimeSpan.FromDays(60);
}
