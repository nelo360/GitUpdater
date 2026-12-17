using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace GitUpdater.Core;

/// <summary>Comprueba la firma digital (Authenticode) de un instalador descargado antes de ejecutarlo.</summary>
public static class Authenticode
{
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_IGNORE = 0;
    private const uint WTD_REVOCATION_CHECK_NONE = 0x10;

    private static Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    /// <summary>
    /// True si el archivo tiene una firma válida (cadena de confianza correcta y archivo sin modificar).
    /// <paramref name="signer"/> es el nombre del firmante, para enseñárselo al usuario.
    /// </summary>
    public static bool IsValid(string path, out string signer)
    {
        signer = "";
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return false;

        var pathPtr = Marshal.StringToHGlobalUni(path);
        var filePtr = IntPtr.Zero;
        var dataPtr = IntPtr.Zero;
        try
        {
            var file = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = pathPtr };
            filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(file, filePtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = filePtr,
                dwStateAction = WTD_STATEACTION_IGNORE,
                dwProvFlags = WTD_REVOCATION_CHECK_NONE,
            };
            dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(data, dataPtr, false);

            var result = WinVerifyTrust(IntPtr.Zero, WintrustActionGenericVerifyV2, dataPtr);
            if (result != 0) return false;
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(pathPtr);
        }

        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile: es la forma sencilla de leer el firmante; la validez ya la ha comprobado WinVerifyTrust
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            // «Nombre (Organización)»: el nombre sencillo a veces es genérico (por ejemplo ".NET").
            var name = cert.GetNameInfo(X509NameType.SimpleName, false);
            var org = System.Text.RegularExpressions.Regex.Match(cert.Subject, @"(?:^|, )O=(?:""([^""]+)""|([^,]+))");
            var organization = org.Success ? (org.Groups[1].Success ? org.Groups[1].Value : org.Groups[2].Value) : "";
            signer = organization.Length > 0 && !name.Contains(organization, StringComparison.OrdinalIgnoreCase) ? $"{name} ({organization})" : name;
        }
        catch
        {
            signer = "(firmante desconocido)";
        }
        return true;
    }
}
