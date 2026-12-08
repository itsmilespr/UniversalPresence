using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace UniversalPresence.Infrastructure;

/// <summary>
/// Comprueba la firma Authenticode de un .exe. El SHA-256 de la release demuestra que la
/// descarga coincide con lo que GitHub publicó, pero no quién lo publicó; la firma sí.
///
/// <see cref="System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile"/>
/// solo extrae el certificado: no dice si el archivo sigue siendo el que se firmó. Por eso
/// el contenido se valida con <c>WinVerifyTrust</c>, que detecta un byte cambiado después
/// de firmar. La cadena y el uso «code signing» se comprueban aparte.
/// </summary>
internal static class UpdateSignature
{
    internal enum Status
    {
        /// <summary>El archivo no lleva firma incrustada.</summary>
        Unsigned,

        /// <summary>Lleva firma, el contenido no cambió y la cadena es de confianza.</summary>
        Valid,

        /// <summary>Lleva firma, pero el contenido o el certificado no son válidos.</summary>
        Invalid,
    }

    // WINTRUST_ACTION_GENERIC_VERIFY_V2
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    internal static Status Check(string path)
    {
        try
        {
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));

            if (!IsCodeSigningCertificate(certificate) || !HasTrustedChain(certificate))
            {
                return Status.Invalid;
            }

            return VerifySignedContent(path) ? Status.Valid : Status.Invalid;
        }
        catch (CryptographicException)
        {
            // Sin firma incrustada. Puede ser un binario sin firmar o uno firmado por
            // catálogo (varios ejecutables de Windows): WinVerifyTrust sabe distinguirlos.
            return VerifySignedContent(path) ? Status.Valid : Status.Unsigned;
        }
        catch
        {
            return Status.Unsigned;
        }
    }

    /// <summary>
    /// Cadena de confianza a una CA del sistema, sin revocación online: la app debe poder
    /// actualizarse sin red hacia el servidor de la CA.
    /// </summary>
    private static bool HasTrustedChain(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();

        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

        return chain.Build(certificate);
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

    /// <summary>
    /// Valida el archivo completo contra la firma incrustada. Devuelve false si la firma no
    /// cubre el contenido actual (modificado después de firmar) o si el certificado no es
    /// de confianza.
    /// </summary>
    private static bool VerifySignedContent(string path)
    {
        var filePath = Marshal.StringToCoTaskMemUni(path);
        var fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var trustData = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());

        try
        {
            Marshal.StructureToPtr(new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePath,
            }, fileInfo, fDeleteOld: false);

            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfo,
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = WtdRevocationCheckNone,
            };

            Marshal.StructureToPtr(data, trustData, fDeleteOld: false);

            var result = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, trustData);

            // Cierra el estado de verificación aunque el resultado sea correcto; sin esto
            // WinVerifyTrust retiene recursos del proveedor.
            data = Marshal.PtrToStructure<WinTrustData>(trustData);
            data.dwStateAction = WtdStateActionClose;
            Marshal.StructureToPtr(data, trustData, fDeleteOld: false);
            _ = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, trustData);

            return result == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(trustData);
            Marshal.FreeHGlobal(fileInfo);
            Marshal.FreeCoTaskMem(filePath);
        }
    }

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckNone = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSipClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWvtStateData;
        public IntPtr pwszUrlReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }

    [DllImport("wintrust.dll", PreserveSig = true, SetLastError = false)]
    private static extern uint WinVerifyTrust(
        IntPtr hwnd,
        [MarshalAs(UnmanagedType.LPStruct)] Guid actionId,
        IntPtr trustData);
}
