using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Ybt.Agent.Core.Security;

/// <summary>Windows'un Authenticode doğrulamasının sonucu.</summary>
public enum SignatureState
{
    /// <summary>Dosyada gömülü imza yok.</summary>
    NotSigned,
    /// <summary>İmza geçerli ve Windows'ta güvenilen bir kök sertifikaya zincirleniyor.</summary>
    Valid,
    /// <summary>İmza var ama doğrulanamadı (güvenilmeyen kök, süresi geçmiş, dosya değişmiş, iptal…).</summary>
    Invalid,
}

/// <summary>
/// Revizyon 64: dosyanın dijital imzasını Windows'un kendi doğrulamasıyla (WinVerifyTrust, WINTRUST_ACTION_GENERIC_VERIFY_V2) okur.
/// Yalnızca OKUR; imza üretmez, güven ayarı değiştirmez. Arayüz göstermez (WTD_UI_NONE), iptal denetimi ağ gerektirmez.
/// </summary>
public static class Authenticode
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const uint TrustENoSignature = 0x800B0100;
    private const uint TrustESubjectFormUnknown = 0x800B0003;
    private const uint TrustEProviderUnknown = 0x800B0001;
    private const uint CryptENotFound = 0x80092009;
    /// <summary>CERT_E_UNTRUSTEDROOT: zincir güvenilmeyen kökte bitiyor (kendinden imzalı sertifika kurulmamış).</summary>
    public const uint CertEUntrustedRoot = 0x800B0109;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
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
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    /// <summary>Dosyanın imza durumu ve (varsa) imzalayanın adı.</summary>
    public static (SignatureState State, string? Signer, uint Code) Check(string path)
    {
        var file = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = path };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        IntPtr pData = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(file, pFile, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE (çevrimdışı saha bilgisayarı)
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x00001000,  // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
            Marshal.StructureToPtr(data, pData, false);
            uint code = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);
            if (code is TrustENoSignature or TrustESubjectFormUnknown or TrustEProviderUnknown or CryptENotFound) return (SignatureState.NotSigned, null, code);
            return (code == 0 ? SignatureState.Valid : SignatureState.Invalid, SignerOf(path), code);
        }
        finally
        {
            Marshal.FreeHGlobal(pFile);
            if (pData != IntPtr.Zero) Marshal.FreeHGlobal(pData);
        }
    }

    private static string? SignerOf(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // Gömülü imzadan imzalayan sertifikayı okumanın tek yolu; doğrulama yukarıda WinVerifyTrust ile.
            using var cert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return new X509Certificate2(cert).GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return null;   // İmzalayan okunamadı; durum WinVerifyTrust sonucudur.
        }
    }

    /// <summary>Kısa Türkçe açıklama (kurulum kaydı / SURUM.txt için).</summary>
    public static string Describe(string path)
    {
        if (!File.Exists(path)) return "dosya yok";
        var (state, signer, code) = Check(path);
        return state switch
        {
            SignatureState.Valid => $"imzalı ve doğrulandı ({signer})",
            // Revizyon 67: kendinden imzalı kurum içi sertifika — imza bütün ama bu bilgisayar yayıncıya güvenmiyor (geçerli imza ≠ güvenilir yayıncı).
            SignatureState.Invalid when code == CertEUntrustedRoot =>
                $"imzalı ({signer ?? "imzalayan okunamadı"}), ancak bu bilgisayar imzalayan sertifikaya GÜVENMİYOR (0x{code:X8}; YBT-CodeSigning.cer yetkili olarak kurulmamış)",
            SignatureState.Invalid => $"imza DOĞRULANAMADI ({signer ?? "imzalayan okunamadı"}, 0x{code:X8})",
            _ => "İMZASIZ",
        };
    }
}
