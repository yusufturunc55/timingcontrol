using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Timing.App;

namespace App.Tests;

/// <summary>
/// Revizyon 38: program sürüm numarası. Sürüm EXE bilgisinden okunur (sabit metin yok), revizyon ve derleme tarihi derleme
/// meta verisinden gelir, sürüm numaralandırma düzeni (0.x.y; her revizyonda son hane +1, 9'dan sonra orta hane +1) korunur.
/// </summary>
public sealed class Revizyon38SurumTests
{
    private static readonly Dictionary<string, string> NoMeta = new(StringComparer.Ordinal);

    [Fact]
    public void Bilgi_surumundeki_derleme_eki_atilir_ve_meta_veri_okunur()
    {
        var p = ProgramVersion.FromAttributes("1.2.3+0123456789abcdef", new Version(1, 2, 3, 0), "1.2.3.0",
            new Dictionary<string, string> { [ProgramVersion.RevisionKey] = "45", [ProgramVersion.BuildTimeKey] = "2027-01-31T09:15:07" });
        Assert.Equal("1.2.3", p.Version);
        Assert.Equal("v1.2.3", p.Short);
        Assert.Equal("1.2.3.0", p.FileVersion);
        Assert.Equal(45, p.Revision);
        Assert.Equal(new DateTime(2027, 1, 31, 9, 15, 7), p.BuildTime);
        Assert.Equal("YBT v1.2.3 (Revizyon 45, derleme 2027-01-31 09:15)", p.ReportTag);
    }

    [Fact]
    public void Eksik_ya_da_bozuk_bilgi_uydurulmaz()
    {
        var fromName = ProgramVersion.FromAttributes(null, new Version(4, 5, 6, 7), null, NoMeta);
        Assert.Equal("4.5.6", fromName.Version);
        Assert.Null(fromName.FileVersion);
        Assert.Null(fromName.Revision);
        Assert.Null(fromName.BuildTime);
        Assert.Equal("YBT v4.5.6", fromName.ReportTag);

        var none = ProgramVersion.FromAttributes("  ", null, " ", new Dictionary<string, string>
        {
            [ProgramVersion.RevisionKey] = "otuz sekiz",
            [ProgramVersion.BuildTimeKey] = "31.01.2027",
        });
        Assert.Equal("?", none.Version);
        Assert.Null(none.Revision);
        Assert.Null(none.BuildTime);

        Assert.Null(ProgramVersion.FromAttributes("1.0.0", null, null, new Dictionary<string, string> { [ProgramVersion.RevisionKey] = "0" }).Revision);
    }

    [Fact]
    public void Derlemeden_okuma_gercek_ozniteliklerle_calisir()
    {
        var p = ProgramVersion.Read(typeof(ProgramVersion).Assembly);
        Assert.Matches(@"^\d+\.\d+\.\d+$", p.Version);
        Assert.DoesNotContain("+", p.Version, StringComparison.Ordinal);
    }

    [Fact]
    public void Masaustu_projesi_surumu_exeye_yazar_ve_revizyon_meta_verisi_tasir()
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot(), "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        string Prop(string name) => csproj.Descendants(name).Single().Value.Trim();

        Assert.Matches(@"^\d+\.\d+\.\d+$", Prop("Version"));
        Assert.True(int.Parse(Prop("YbtRevision")) > 0);
        Assert.Equal("false", Prop("IncludeSourceRevisionInInformationalVersion"));
        var meta = csproj.Descendants("AssemblyMetadata").ToDictionary(e => (string)e.Attribute("Include")!, e => (string)e.Attribute("Value")!);
        Assert.Equal("$(YbtRevision)", meta[ProgramVersion.RevisionKey]);
        Assert.Contains("DateTime]::Now", meta[ProgramVersion.BuildTimeKey], StringComparison.Ordinal);
    }

    [Fact]
    public void Arayuz_kodunda_surum_numarasi_sabit_yazilmaz()
    {
        string root = RepoRoot();
        var csproj = XDocument.Load(Path.Combine(root, "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        string version = csproj.Descendants("Version").Single().Value.Trim();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), $@"(?<![\d.]){Regex.Escape(version)}(?![\d.])"))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Surum_numaralandirma_duzeni_ve_degisiklik_kaydi_uyumlu()
    {
        string root = RepoRoot();
        var csproj = XDocument.Load(Path.Combine(root, "src", "Timing.Desktop", "Timing.Desktop.csproj"));
        string version = csproj.Descendants("Version").Single().Value.Trim();
        string revision = csproj.Descendants("YbtRevision").Single().Value.Trim();

        var headings = File.ReadLines(Path.Combine(root, "CHANGELOG.md"))
            .Select(l => Regex.Match(l, @"^## .*Sürüm (\d+\.\d+\.\d+): Revizyon (\d+)"))
            .Where(m => m.Success)
            .Take(2)
            .ToList();
        Assert.Equal(2, headings.Count);
        // En üstteki kayıt EXE'nin sürümü ve revizyonudur (her revizyonda birlikte güncellenir).
        Assert.Equal(version, headings[0].Groups[1].Value);
        Assert.Equal(revision, headings[0].Groups[2].Value);
        // Düzen: bir önceki sürümden sonra gelen numara (0.8.9 → 0.9.0, 0.9.5 → 0.9.6).
        var prev = Version.Parse(headings[1].Groups[1].Value);
        var expected = prev.Build >= 9 ? new Version(prev.Major, prev.Minor + 1, 0) : new Version(prev.Major, prev.Minor, prev.Build + 1);
        Assert.Equal(expected.ToString(3), version);
    }

    private static string RepoRoot([CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TimingControlCenter.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Depo kökü bulunamadı: " + source);
    }
}
