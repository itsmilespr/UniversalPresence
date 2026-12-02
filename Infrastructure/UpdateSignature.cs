using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace UniversalPresence.Infrastructure;

/// <summary>
/// Comprueba la firma Authenticode de un .exe. El SHA-256 de la release demuestra que la
/// descarga coincide con lo que GitHub publicó, pero no quién lo publicó; la firma sí.
/// </summary>
internal static class UpdateSignature
{
    internal enum Status
    {
        /// <summary>El archivo no lleva firma incrustada.</summary>
        Unsigned,

        /// <summary>Lleva firma y la cadena de confianza es válida.</summary>
        Valid,

        /// <summary>Lleva firma, pero el certificado no encadena a una CA de confianza.</summary>
        Invalid,
    }

    internal static Status Check(string path)
    {
        try
        {
            var certificate = X509Certificate.CreateFromSignedFile(path);

            using var signed = new X509Certificate2(certificate);
            using var chain = new X509Chain();

            // Sin comprobación de revocación: la app debe poder actualizarse sin red hacia
            // el servidor de la CA. La cadena y la fecha del certificado sí se validan.
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

            if (!chain.Build(signed))
            {
                return Status.Invalid;
            }

            return IsCodeSigningCertificate(signed) ? Status.Valid : Status.Invalid;
        }
        catch (CryptographicException)
        {
            // Sin firma incrustada (lo habitual hasta que haya certificado).
            return Status.Unsigned;
        }
        catch
        {
            return Status.Unsigned;
        }
    }

    private static bool IsCodeSigningCertificate(X509Certificate2 certificate)
    {
        foreach (var extension in certificate.Extensions)
        {
            if (extension is X509EnhancedKeyUsageExtension usage)
            {
                return usage.EnhancedKeyUsages
                    .Cast<Oid>()
                    .Any(oid => oid.Value == "1.3.6.1.5.5.7.3.3");
            }
        }

        // Sin extensión EKU no se puede afirmar que no sirva para firmar código.
        return true;
    }
}
