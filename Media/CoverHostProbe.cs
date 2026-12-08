using System.Net.Http.Headers;
using System.Text.Json;

namespace UniversalPresence.Media;

/// <summary>Resultado de comprobar el host propio de portadas desde Ajustes.</summary>
public enum CoverHostProbeStatus
{
    Ok,
    Unreachable,
    MissingHost,
    Unauthorized,
    UploadFailed,
    DeleteFailed,
}

/// <summary>
/// Comprueba el host propio de portadas de punta a punta: sube una imagen de prueba y la
/// borra con el mismo token. Así el usuario sabe si la URL y la clave están bien antes de
/// quedarse sin carátulas, sin tener que esperar a que suene una canción ni revisar el log.
/// </summary>
public static class CoverHostProbe
{
    // PNG 1x1 válido: el host comprueba los magic bytes, así que la prueba pasa su validación.
    private static readonly byte[] TestImage = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public static async Task<(CoverHostProbeStatus Status, string Detail)> RunAsync(
        string baseUrl,
        string token,
        CancellationToken cancellationToken)
    {
        var root = (baseUrl ?? string.Empty).Trim().TrimEnd('/');

        if (!Uri.TryCreate(root, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return (CoverHostProbeStatus.MissingHost, "https");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return (CoverHostProbeStatus.Unauthorized, "token");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, root + "/upload")
            {
                Content = new ByteArrayContent(TestImage),
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            request.Headers.Add("X-Upload-Token", token.Trim());

            using var response = await SharedHttp.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                return (CoverHostProbeStatus.Unauthorized, "401");
            }

            if (!response.IsSuccessStatusCode)
            {
                return (CoverHostProbeStatus.UploadFailed, ((int)response.StatusCode).ToString());
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!document.RootElement.TryGetProperty("url", out var urlElement)
                || urlElement.GetString() is not { Length: > 0 } url)
            {
                return (CoverHostProbeStatus.UploadFailed, "url");
            }

            // Se borra la prueba para no dejar imágenes sueltas en el bucket del usuario.
            using var delete = new HttpRequestMessage(HttpMethod.Delete, url);
            delete.Headers.Add("X-Upload-Token", token.Trim());

            using var deleteResponse = await SharedHttp.SendAsync(delete, cancellationToken).ConfigureAwait(false);

            return deleteResponse.IsSuccessStatusCode
                ? (CoverHostProbeStatus.Ok, "")
                : (CoverHostProbeStatus.DeleteFailed, ((int)deleteResponse.StatusCode).ToString());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (CoverHostProbeStatus.Unreachable, "timeout");
        }
        catch (Exception ex)
        {
            return (CoverHostProbeStatus.Unreachable, ex.GetType().Name);
        }
    }

    /// <summary>Cliente compartido: la prueba no debe crear un socket nuevo por llamada.</summary>
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(12) };
}
