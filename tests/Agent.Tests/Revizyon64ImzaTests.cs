using Ybt.Agent.Core.Security;

namespace Agent.Tests;

/// <summary>Revizyon 64: Windows Authenticode doğrulaması (yalnızca okur). İmzasız dosya imzalı gösterilmez, değiştirilmiş imzalı dosya geçersizdir.</summary>
public sealed class Revizyon64ImzaTests
{
    private static string CoreLib => Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll");

    [Fact]
    public void Microsoft_imzali_dosya_gecerli()
    {
        string signed = CoreLib;   // System.Private.CoreLib.dll (Microsoft, gömülü Authenticode)
        var (state, signer, _) = Authenticode.Check(signed);
        Assert.Equal(SignatureState.Valid, state);
        Assert.False(string.IsNullOrWhiteSpace(signer));   // imzalayan ad (ör. ".NET" / Microsoft)
        Assert.StartsWith("imzalı ve doğrulandı", Authenticode.Describe(signed));
    }

    [Fact]
    public void Imzasiz_dosya_IMZASIZ_ve_degistirilmis_dosya_gecersiz()
    {
        string dir = Path.Combine(Path.GetTempPath(), "r64-imza-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string unsigned = Path.Combine(dir, "imzasiz.dll");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Agent.Tests.dll"), unsigned);
            Assert.Equal(SignatureState.NotSigned, Authenticode.Check(unsigned).State);
            Assert.Equal("İMZASIZ", Authenticode.Describe(unsigned));

            string tampered = Path.Combine(dir, "degismis.dll");
            File.Copy(CoreLib, tampered);
            var bytes = File.ReadAllBytes(tampered);
            bytes[bytes.Length / 2] ^= 0xFF;   // imzalı içerikte tek bayt değişikliği
            File.WriteAllBytes(tampered, bytes);
            Assert.Equal(SignatureState.Invalid, Authenticode.Check(tampered).State);
            Assert.StartsWith("imza DOĞRULANAMADI", Authenticode.Describe(tampered));
            Assert.Equal("dosya yok", Authenticode.Describe(Path.Combine(dir, "yok.exe")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
