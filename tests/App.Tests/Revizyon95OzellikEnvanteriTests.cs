using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace App.Tests;

/// <summary>
/// Revizyon 95: KALICI ÖZELLİK KORUMA SİSTEMİ belgede kalmasın diye kalite kapısına bağlanır. YBT_FEATURES.md (özellik envanteri),
/// REGRESSION_TESTS.md (sürüm başına senaryolar), docs/OZELLIK_DENETIM_RAPORU.md (eksik / bozuk özellikler) ve CLAUDE.md kuralı birbiriyle ve
/// kodla tutarlı olmalı: her özellikte zorunlu alanlar, geçerli durum, VAR OLAN test sınıfları ve tanılamalar; envanter sürümü = program sürümü.
/// Bu testlerden biri başarısızsa derle.ps1 sürüm üretmez.
/// </summary>
[Trait("Kategori", "StatikAnaliz")]
public class Revizyon95OzellikEnvanteriTests
{
    private static readonly string[] Fields =
    [
        "Amaç", "Beklenen davranış", "Ekranlar", "Bileşenler", "Hesaplama kuralları", "Kabul kriterleri", "Regresyon testleri", "Durum", "Son doğrulama",
    ];

    private static readonly string[] Statuses =
    [
        "Tamamlandı ve doğrulandı", "Geliştirildi ancak gerçek donanım testi bekliyor", "Eksik geliştirildi", "Henüz geliştirilmedi",
        "Regresyon nedeniyle bozuldu",
    ];

    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts])).Replace("\r\n", "\n", StringComparison.Ordinal);

    private sealed record Feature(string Id, string Name, Dictionary<string, string> Values);

    private static List<Feature> Features()
    {
        var list = new List<Feature>();
        var heading = new Regex(@"^### (F-\d{3}) — (.+)$", RegexOptions.Multiline);
        var text = Read("YBT_FEATURES.md");
        var matches = heading.Matches(text);
        for (int i = 0; i < matches.Count; i++)
        {
            int start = matches[i].Index + matches[i].Length;
            int end = i + 1 < matches.Count ? matches[i + 1].Index : text.Length;
            string body = text[start..end];
            int nextSection = body.IndexOf("\n## ", StringComparison.Ordinal);
            if (nextSection >= 0) body = body[..nextSection];
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(body, @"^- \*\*(.+?):\*\*[ ]?(.*)$", RegexOptions.Multiline)) values[m.Groups[1].Value] = m.Groups[2].Value.Trim();
            list.Add(new Feature(matches[i].Groups[1].Value, matches[i].Groups[2].Value.Trim(), values));
        }
        return list;
    }

    private static (string Version, string Revision) Csproj()
    {
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        return (doc.Descendants("Version").First().Value.Trim(), doc.Descendants("YbtRevision").First().Value.Trim());
    }

    [Fact]
    public void Envanter_surumu_program_surumuyle_ayni()
    {
        var (version, revision) = Csproj();
        Assert.Contains($"Sürüm: {version} (Revizyon {revision})", Read("YBT_FEATURES.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void Her_ozellik_benzersiz_kimlikli_ve_zorunlu_alanlari_dolu()
    {
        var features = Features();
        Assert.True(features.Count >= 60, $"Envanterde yalnızca {features.Count} özellik var (kayıt silinmez).");
        var dup = features.GroupBy(f => f.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dup.Count == 0, "Tekrarlanan özellik kimliği: " + string.Join(", ", dup));
        var problems = new List<string>();
        foreach (var f in features)
        {
            foreach (var field in Fields)
            {
                if (!f.Values.TryGetValue(field, out var v) || v.Length == 0) problems.Add($"{f.Id} ({f.Name}): \"{field}\" alanı eksik / boş");
            }
            if (f.Values.TryGetValue("Durum", out var st) && !Statuses.Contains(st)) problems.Add($"{f.Id}: geçersiz durum \"{st}\"");
            if (f.Values.TryGetValue("Durum", out var s2) && s2 != "Henüz geliştirilmedi" && f.Values.GetValueOrDefault("Regresyon testleri") is "—" or null)
                problems.Add($"{f.Id}: geliştirilmiş özelliğin regresyon testi yok");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Envanterdeki_test_siniflari_ve_tanilamalar_gercekten_var()
    {
        string testsDir = Path.Combine(RepoRoot(), "tests");
        var classes = Directory.EnumerateFiles(testsDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bclass\s+([A-Za-z0-9_]+)").Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);
        string app = Read("src", "Timing.Desktop", "App.xaml.cs");
        var missing = new List<string>();
        foreach (var f in Features())
        {
            string tests = f.Values.GetValueOrDefault("Regresyon testleri") ?? "";
            foreach (Match m in Regex.Matches(tests, @"`([A-Z][A-Za-z0-9_]*Tests)`"))
            {
                if (!classes.Contains(m.Groups[1].Value)) missing.Add($"{f.Id}: test sınıfı {m.Groups[1].Value} yok");
            }
            foreach (Match m in Regex.Matches(tests, @"`(--r[0-9a-z\-]+)`"))
            {
                if (!app.Contains($"\"{m.Groups[1].Value}\"", StringComparison.Ordinal)) missing.Add($"{f.Id}: tanılama {m.Groups[1].Value} yok");
            }
        }
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Fact]
    public void Eksik_ve_bozuk_ozellikler_denetim_raporunda_listelenir()
    {
        string report = Read("docs", "OZELLIK_DENETIM_RAPORU.md");
        var notDone = Features().Where(f => f.Values.GetValueOrDefault("Durum") != "Tamamlandı ve doğrulandı").ToList();
        var absent = notDone.Where(f => !report.Contains(f.Id, StringComparison.Ordinal)).Select(f => $"{f.Id} ({f.Values["Durum"]})").ToList();
        Assert.True(absent.Count == 0, "Denetim raporunda olmayan eksik / bekleyen özellik: " + string.Join(", ", absent));
    }

    [Fact]
    public void Regresyon_senaryolari_bu_surumu_icerir_ve_kural_claude_md_de()
    {
        var (version, revision) = Csproj();
        Assert.Contains($"## {version} — Revizyon {revision}", Read("REGRESSION_TESTS.md"), StringComparison.Ordinal);
        string claude = Read("CLAUDE.md");
        Assert.Contains("ÖZELLİK KORUMA KURALI", claude, StringComparison.Ordinal);
        Assert.Contains("YBT_FEATURES.md", claude, StringComparison.Ordinal);
        Assert.Contains("REGRESSION_TESTS.md", claude, StringComparison.Ordinal);
    }
}
