using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace App.Tests;

/// <summary>
/// Revizyon 49: kalıcı geliştirme kurallarının otomatik denetimi (kaynak kodu taraması). Kurallar yalnızca belgede kalmaz; bu testlerden biri
/// başarısızsa derle.ps1 kalite kapısı sürümü üretmez. Tanılama dosyaları (*Diagnostics.cs) kendi araçlarını kullanabilir, kurallar ürün kodu içindir.
/// </summary>
[Trait("Kategori", "StatikAnaliz")]
public class Revizyon49MimariKurallarTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Src => Path.Combine(RepoRoot(), "src");

    /// <summary>Ürün kaynak dosyaları (tanılama ve derleme çıktıları hariç).</summary>
    private static IEnumerable<string> ProductFiles() =>
        Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !Path.GetFileName(f).Contains("Diagnostics", StringComparison.Ordinal));

    /// <summary>Açıklama satırları (//, ///) çıkarılmış kod satırları.</summary>
    private static IEnumerable<(string File, int Line, string Text)> CodeLines(IEnumerable<string> files) =>
        files.SelectMany(f => File.ReadLines(f).Select((t, i) => (File: Path.GetRelativePath(RepoRoot(), f), Line: i + 1, Text: t)))
             .Where(l => !l.Text.TrimStart().StartsWith("//", StringComparison.Ordinal));

    private static string Code(string file) =>
        string.Join("\n", File.ReadLines(file).Select(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) ? "" : l));

    [Fact]
    public void Kaynak_dosyalari_bulunuyor()
    {
        // Diğer kuralların boş klasörde "geçmesini" önler.
        Assert.True(ProductFiles().Count() > 100, "src altında ürün kaynak dosyası bulunamadı: " + Src);
    }

    [Fact]
    public void Arayuz_agacinda_gezinme_yalnizca_UiTree_ile()
    {
        // Kök neden (Revizyon 49): her ekran kendi ağaç yürüyüşünü yazıyordu; metin parçası (Run) tıklanınca
        // "… bir Visual veya Visual3D değil" hatası farklı ekranlarda yeniden ortaya çıktı.
        var bad = CodeLines(ProductFiles().Where(f => Path.GetFileName(f) != "UiTree.cs"))
            .Where(l => l.Text.Contains("VisualTreeHelper.GetParent", StringComparison.Ordinal)
                        || l.Text.Contains("ContainerFromElement", StringComparison.Ordinal))
            .Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(bad.Count == 0, "Ağaçta yukarı gezinme yalnızca UiTree üzerinden yapılmalı: " + string.Join(", ", bad));
    }

    [Fact]
    public void Arayuzden_geri_alma_yalnizca_onay_penceresiyle()
    {
        // Revizyon 80 (GERİ AL ONAY STANDARDI): arayüz (Timing.Desktop, YBT.Client) geri almayı doğrudan çağırmaz; ortak UndoConfirm akışı
        // (önizleme → koyu temalı onay penceresi → EventRuntime.ConfirmUndo) kullanılır.
        var ui = ProductFiles().Where(f => f.Contains($"{Path.DirectorySeparatorChar}Timing.Desktop{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                           || f.Contains($"{Path.DirectorySeparatorChar}YBT.Client{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ui);
        var bad = CodeLines(ui)
            .Where(l => l.Text.Contains(".UndoLast(", StringComparison.Ordinal) || l.Text.Contains("UndoPassOperation(", StringComparison.Ordinal))
            .Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(bad.Count == 0, "Arayüz geri almayı UndoConfirm.Run ile (onay penceresi) yapmalı: " + string.Join(", ", bad));
    }

    [Fact]
    public void Bos_catch_blogu_yok()
    {
        // Beklenen durumlar (kapanışta iptal vb.) yakalanabilir, ama blokta NEDENİ yazan açıklama bulunmalı; ne kod ne açıklama olan blok yasak.
        var empty = new Regex(@"catch\s*(\([^)]*\))?\s*(when\s*\([^)]*\)\s*)?\{\s*\}", RegexOptions.Compiled);
        var bad = ProductFiles().Where(f => empty.IsMatch(File.ReadAllText(f))).Select(f => Path.GetRelativePath(RepoRoot(), f)).ToList();
        Assert.True(bad.Count == 0, "Hata sessizce yutulmamalı (boş catch): " + string.Join(", ", bad));
    }

    [Fact]
    public void Her_pencere_ortak_basliga_baglanir()
    {
        // Doğrudan Window'dan türeyen her sınıf (taban pencereler) kurucusunda WindowFrame.Apply çağırır; diğer pencereler bu tabanlardan türer.
        var direct = new Regex(@"class\s+(\w+)\s*(\([^)]*\))?\s*:\s*Window\b", RegexOptions.Compiled);
        var bad = new List<string>();
        foreach (var f in ProductFiles())
        {
            string code = Code(f);
            foreach (Match m in direct.Matches(code))
                if (!code.Contains("WindowFrame.Apply(this)", StringComparison.Ordinal)) bad.Add(m.Groups[1].Value);
        }
        Assert.True(bad.Count == 0, "Ortak pencere başlığı (WindowFrame.Apply) uygulanmayan pencere: " + string.Join(", ", bad));
    }

    [Fact]
    public void Async_void_isleyiciler_hatayi_yakalar()
    {
        // async void'den kaçan istisna programı kapatır; her biri try/catch ya da ortak korumayla (Guard / Safely / RunDataAction) çalışır.
        var start = new Regex(@"async void (\w+)\(", RegexOptions.Compiled);
        var next = new Regex(@"\n    (private|public|internal|protected) ", RegexOptions.Compiled);
        var bad = new List<string>();
        foreach (var f in ProductFiles())
        {
            string code = Code(f);
            foreach (Match m in start.Matches(code))
            {
                int end = next.Match(code, m.Index + m.Length) is { Success: true } n ? n.Index : code.Length;
                string body = code[m.Index..end];
                if (!(body.Contains("try", StringComparison.Ordinal) || body.Contains("Guard(", StringComparison.Ordinal)
                      || body.Contains("Safely(", StringComparison.Ordinal) || body.Contains("RunDataAction(", StringComparison.Ordinal)))
                    bad.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}");
            }
        }
        Assert.True(bad.Count == 0, "Hata korumasız async void: " + string.Join(", ", bad));
    }

    [Fact]
    public void Ham_okumalari_silen_ya_da_degistiren_SQL_yok()
    {
        var sql = new Regex(@"(DELETE\s+FROM|UPDATE)\s+raw_reads\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var bad = CodeLines(ProductFiles()).Where(l => sql.IsMatch(l.Text)).Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(bad.Count == 0, "Ham chip okumaları silinemez / değiştirilemez: " + string.Join(", ", bad));
    }

    [Fact]
    public void Kullaniciya_ozel_sabit_yol_yok()
    {
        // Yarışa / bilgisayara özel kod yasak: kullanıcı klasörü, masaüstü yolu kaynak koda yazılmaz (yollar ayardan / ortam değişkeninden gelir).
        var path = new Regex(@"""[^""]*([A-Za-z]:\\\\Users\\\\|\\\\Desktop\\\\|Masaüstü\\\\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var bad = CodeLines(ProductFiles()).Where(l => path.IsMatch(l.Text)).Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(bad.Count == 0, "Kaynak kodda kullanıcıya özel sabit yol: " + string.Join(", ", bad));
    }

    [Fact]
    public void Sabit_IP_adresi_yalnizca_izinli_yerlerde()
    {
        // Sahte / yarışa özel cihaz adresi uydurulmaz. İzinli: 0.0.0.0 (dosya kaynağı), 127.0.0.1 (bu bilgisayar) ve kullanıcının beyan ettiği
        // ilk test cihazının varsayılan adresi (AppSettings.DefaultHost, HARDWARE_PROTOCOL.md).
        var ip = new Regex(@"""(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})", RegexOptions.Compiled);
        var allowed = new HashSet<string> { "0.0.0.0", "127.0.0.1" };
        var bad = CodeLines(ProductFiles())
            .SelectMany(l => ip.Matches(l.Text).Select(m => (l.File, l.Line, Ip: m.Groups[1].Value)))
            .Where(x => !allowed.Contains(x.Ip) && !x.File.EndsWith("AppSettings.cs", StringComparison.Ordinal))
            .Select(x => $"{x.File}:{x.Line} {x.Ip}").ToList();
        Assert.True(bad.Count == 0, "Kaynak kodda izinsiz sabit IP: " + string.Join(", ", bad));
    }

    [Fact]
    public void Uyarilar_derlemeyi_durdurur()
    {
        string props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"));
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", props);
    }
}
