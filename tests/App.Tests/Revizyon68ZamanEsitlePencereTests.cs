using System.Runtime.CompilerServices;

namespace App.Tests;

/// <summary>
/// Revizyon 68 (kullanıcı isteği): sade Zamanı Eşitle penceresi — yalnızca "Reader Saati" ve "NTP Saati (UTC…)" kutuları, tek eylem "Eşitle",
/// ek onay YOK, başarı pencerede tek satır, hata ayrı kısa pencerede, teknik ayrıntılar yalnızca günlükte. İş mantığı (ölçüm, NTP, aktif yarış
/// engeli, setdate + yeniden ölçüm) değişmedi. Pencerenin gerçek WPF sınaması tanılama <c>--r63</c>'tedir (kalite kapısı 6. aşama).
/// </summary>
public class Revizyon68ZamanEsitlePencereTests
{
    private static string DialogSource()
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "MainWindow.Revision54.cs"));
        int a = text.IndexOf("internal FormDialog? CreateSyncClockDialog", StringComparison.Ordinal);
        int b = text.IndexOf("private async Task RefreshReferenceAsync", StringComparison.Ordinal);
        Assert.True(a > 0 && b > a, "CreateSyncClockDialog bulunamadı");
        return text[a..b];
    }

    [Fact]
    public void Pencerede_yalnizca_iki_saat_kutusu_ve_Esitle_var()
    {
        string s = DialogSource();
        Assert.Contains("\"Reader Saati\"", s, StringComparison.Ordinal);
        Assert.Contains("\"NTP Saati (\"", s, StringComparison.Ordinal);
        Assert.Contains("\"Eşitle\"", s, StringComparison.Ordinal);
        // Kaldırılan alanlar / düğmeler / onay kutusu
        foreach (string gone in new[]
                 {
                     "Bilgisayar tarihi", "tahmini", "Eşitleme öncesi fark", "Eşitleme sonrası fark", "Ölçüm belirsizliği", "Bağlantı gecikmesi",
                     "Toplam eşitleme süresi", "Kullanılan sorgu", "Kullanılan protokol", "Son eşitleme zamanı", "Kontrol bağlantısı", "Cihaz doğrulaması",
                     "Yeniden Ölç", "Referansı Yeniden Ölç", "AddCheck(", "AddNote(",
                 })
        {
            Assert.DoesNotContain(gone, s, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Esitle_ek_onay_sormaz_aktif_yaris_engeli_korunur()
    {
        string s = DialogSource();
        Assert.DoesNotContain("FormDialog.Confirm", s, StringComparison.Ordinal);
        Assert.DoesNotContain("ayarlansın mı", s, StringComparison.Ordinal);
        Assert.Contains("rt.ClockChangeBlocker()", s, StringComparison.Ordinal);
        Assert.Contains("rt.SyncReaderClockAsync(readerId, Environment.UserName)", s, StringComparison.Ordinal);
        Assert.Contains("Reader saati başarıyla eşitlendi.", s, StringComparison.Ordinal);
    }

    [Fact]
    public void Hata_ayri_pencerede_kisa_teknik_ayrinti_gunlukte()
    {
        string s = DialogSource();
        Assert.Contains("MessageBox.Show(d, message", s, StringComparison.Ordinal);
        Assert.Contains("ClockErrorText(message)", s, StringComparison.Ordinal);
        Assert.Contains("rt.LogInfo($\"Zamanı Eşitle sonucu", s, StringComparison.Ordinal);
        Assert.Contains("rt.LogInfo($\"Zamanı Eşitle ölçümü", s, StringComparison.Ordinal);
    }

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
