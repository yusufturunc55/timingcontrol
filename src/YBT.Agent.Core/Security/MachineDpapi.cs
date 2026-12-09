using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Ybt.Agent.Core.Security;

/// <summary>
/// Revizyon 62: Windows DPAPI, MAKİNE kapsamı (CRYPTPROTECT_LOCAL_MACHINE). Servis (LocalService) ve yöneticiler aynı veriyi çözebilir;
/// erişim dosya izinleriyle sınırlanır. Ek NuGet paketi yok (YBT.exe'deki Timing.Storage.CentralSecretStore ile aynı yöntem; o kullanıcı kapsamlıdır).
/// </summary>
internal static class MachineDpapi
{
    private const int CryptProtectUiForbidden = 0x1;
    private const int CryptProtectLocalMachine = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    public static byte[] Protect(byte[] clear, byte[] entropy) => Transform(clear, entropy, protect: true);

    public static byte[] Unprotect(byte[] cipher, byte[] entropy) => Transform(cipher, entropy, protect: false);

    private static byte[] Transform(byte[] input, byte[] entropy, bool protect)
    {
        var inHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DataBlob { Size = input.Length, Data = inHandle.AddrOfPinnedObject() };
            var ent = new DataBlob { Size = entropy.Length, Data = entHandle.AddrOfPinnedObject() };
            int flags = CryptProtectUiForbidden | CryptProtectLocalMachine;
            bool ok = protect
                ? CryptProtectData(ref dataIn, "YBT Agent", ref ent, IntPtr.Zero, IntPtr.Zero, flags, out var dataOut)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out dataOut);
            if (!ok) throw new CryptographicException(Marshal.GetLastPInvokeError());
            try
            {
                byte[] result = new byte[dataOut.Size];
                Marshal.Copy(dataOut.Data, result, 0, dataOut.Size);
                return result;
            }
            finally
            {
                if (dataOut.Data != IntPtr.Zero) LocalFree(dataOut.Data);
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }
}
