using System.Text;
using Timing.Storage;

namespace Storage.Tests;

/// <summary>Revizyon 38: hata kayıtları program sürümünü kendiliğinden içerir; ekrandaki olay listesi ve bilgi satırları değişmez.</summary>
public sealed class Revizyon38LogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ybt-r38-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string[] Lines() => File.ReadAllLines(Path.Combine(_dir, $"tcc-{DateTime.Now:yyyyMMdd}.log"), Encoding.UTF8);

    [Fact]
    public void Hata_satirina_program_surumu_eklenir_bilgi_satirina_eklenmez()
    {
        var log = new AppLog(_dir) { ProgramTag = "YBT v1.2.3 (Revizyon 45)" };
        var seen = new List<LogEntry>();
        log.EntryAdded += seen.Add;

        log.Info("bilgi");
        log.Warn("uyarı", "u-ayrıntı");
        log.Error("hata yalın");
        log.Error("hata ayrıntılı", "satır1\nsatır2");
        log.Error("hata istisna", new InvalidOperationException("patladı"));

        var lines = Lines();
        Assert.Equal(5, lines.Length);
        Assert.EndsWith("[BILGI] bilgi", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("[UYARI] uyarı | u-ayrıntı", lines[1], StringComparison.Ordinal);
        Assert.EndsWith("[HATA] hata yalın | Program: YBT v1.2.3 (Revizyon 45)", lines[2], StringComparison.Ordinal);
        Assert.EndsWith("[HATA] hata ayrıntılı | Program: YBT v1.2.3 (Revizyon 45) | satır1 ⏎ satır2", lines[3], StringComparison.Ordinal);
        Assert.Contains("| Program: YBT v1.2.3 (Revizyon 45) | System.InvalidOperationException: patladı", lines[4], StringComparison.Ordinal);

        // Ekrana giden kayıt değişmez.
        Assert.Null(seen[2].Detail);
        Assert.Equal("satır1\nsatır2", seen[3].Detail);
    }

    [Fact]
    public void Surum_atanmamissa_satir_eskisi_gibidir()
    {
        var log = new AppLog(_dir);
        log.Error("hata", "ayrıntı");
        Assert.EndsWith("[HATA] hata | ayrıntı", Assert.Single(Lines()), StringComparison.Ordinal);
    }
}
