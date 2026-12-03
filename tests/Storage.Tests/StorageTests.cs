using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tcc-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class EventDatabaseTests
{
    private static readonly Guid Session = Guid.NewGuid();

    private static RawRead Read(string tag, int second, int readerId = 1, string? flag = null)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, tag, 0, 1, new DateTime(2026, 12, 6, 9, 0, 0).AddSeconds(second), flag));
        return new RawRead(readerId, Session, p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, p.Tag.SeenFlag,
            new DateTime(2026, 12, 6, 6, 0, 0, DateTimeKind.Utc).AddSeconds(second), 1000 + second);
    }

    [Fact]
    public void Yaris_olusturulur_kapatilir_ve_ayni_bilgilerle_acilir()
    {
        using var dir = new TempDir();
        string path = dir.File("a.tcc");
        using (var db = EventDatabase.Create(path, "İstanbul Maratonu", DataClass.Real))
        {
            var race = db.SaveRace(new Race(0, "Marathon", 1, 42195, 1, new DateTime(2026, 12, 6, 9, 0, 0), 0));
            var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 2, 0));
            db.SaveReader(new ReaderConfig(0, "Finish-1", "172.29.7.7", 10000, point.Id, true));
            db.SaveAthletes([new Athlete(0, " 101 ", "058AAAAAAAA1", "Ayşe", "Yılmaz", race.Id, "TUR", "Kulüp", "K", "30-34", AthleteStatus.Dnf)]);
            db.AddManualTime("101", point.Id, new DateTime(2026, 12, 6, 12, 0, 0), "hakem");
        }

        using var again = EventDatabase.Open(path);
        Assert.Equal("İstanbul Maratonu", again.Name);
        Assert.Equal(DataClass.Real, again.DataClass);
        Assert.Equal(new Race(1, "Marathon", 1, 42195, 1, new DateTime(2026, 12, 6, 9, 0, 0), 0), Assert.Single(again.GetRaces()));
        Assert.Equal(new TimingPoint(1, "Finish", PointKind.Finish, 2, 0), Assert.Single(again.GetPoints()));
        Assert.Equal(new ReaderConfig(1, "Finish-1", "172.29.7.7", 10000, 1, true), Assert.Single(again.GetReaders()));
        // Göğüs numarası kırpılır; chip ID metin olarak aynen korunur (Revizyon 03: büyük/küçük harf değiştirilmez).
        Assert.Equal(new Athlete(1, "101", "058AAAAAAAA1", "Ayşe", "Yılmaz", 1, "TUR", "Kulüp", "K", "30-34", AthleteStatus.Dnf), Assert.Single(again.GetAthletes()));
        var manual = Assert.Single(again.GetManualTimes());
        Assert.Equal(("101", 1, new DateTime(2026, 12, 6, 12, 0, 0), "hakem"), (manual.Bib, manual.PointId, manual.Time, manual.Note));

        var info = EventDatabase.Peek(path);
        Assert.Equal(("İstanbul Maratonu", DataClass.Real), (info!.Name, info.DataClass));
    }

    [Fact]
    public void Var_olan_dosyanin_ustune_yazilmaz()
    {
        using var dir = new TempDir();
        string path = dir.File("a.tcc");
        using (EventDatabase.Create(path, "Bir", DataClass.Real))
        {
        }
        Assert.Throws<IOException>(() => EventDatabase.Create(path, "İki", DataClass.Sim));
        using var db = EventDatabase.Open(path);
        Assert.Equal("Bir", db.Name);
    }

    [Fact]
    public void Veri_sinifi_sonradan_degistirilemez()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("a.tcc"), "Sim", DataClass.Sim);
        Assert.Throws<InvalidOperationException>(() => db.SetSetting("data_class", "REAL"));
        Assert.Equal(DataClass.Sim, db.DataClass);
    }

    [Fact]
    public void Ham_okumalar_aynen_saklanir_ve_ayni_chipin_tekrarlari_ayri_kayittir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("a.tcc"), "T", DataClass.Sim);
        var same = Read("0580017164f0", 5, flag: "FS");

        Assert.Equal(3, db.AppendReads([same, same, same]));
        db.AppendReads([new RawRead(1, Session, "Controller 6.1; \"x\"", RecordKind.Unknown, false, null, null, null, DateTime.UtcNow, 1)]);

        var rows = db.ReadsAfter(0, 100);
        Assert.Equal(4, rows.Count);
        Assert.Equal([1L, 2L, 3L, 4L], rows.Select(r => r.Seq));
        Assert.All(rows.Take(3), r =>
        {
            Assert.Equal(same.RawLine, r.RawLine);
            Assert.Equal("0580017164f0", r.TagId);
            Assert.Equal(new DateTime(2026, 12, 6, 9, 0, 5), r.ReaderTime);
            Assert.Equal("FS", r.SeenFlag);
            Assert.True(r.LrcOk);
            Assert.Equal(DateTimeKind.Utc, r.PcReceivedUtc.Kind);
        });
        Assert.Equal("Controller 6.1; \"x\"", rows[3].RawLine);
        Assert.Null(rows[3].TagId);
        Assert.Equal(4, db.RawCount);
        Assert.Equal(3, db.ReadsForTag("0580017164F0").Count);
    }

    [Theory]
    [InlineData("UPDATE raw_reads SET raw_line='x';")]
    [InlineData("UPDATE raw_reads SET reader_ticks=0 WHERE local_seq=1;")]
    [InlineData("DELETE FROM raw_reads WHERE local_seq=1;")]
    [InlineData("DELETE FROM raw_reads;")]
    public void Ham_okumalar_veritabani_duzeyinde_degistirilemez_ve_silinemez(string sql)
    {
        using var dir = new TempDir();
        string path = dir.File("a.tcc");
        using var db = EventDatabase.Create(path, "T", DataClass.Real);
        var read = Read("0580017164f0", 5);
        db.AppendReads([read]);

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = sql;
            Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
        }
        Assert.Equal(read.RawLine, Assert.Single(db.ReadsAfter(0, 10)).RawLine);
    }

    [Fact]
    public void Gecerli_chip_okumalari_kayit_sirasiyla_akitilir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("a.tcc"), "T", DataClass.Sim);
        var bad = Read("0580017164f0", 7) with { LrcOk = false };
        db.AppendReads([Read("0580017164f0", 9, readerId: 2), bad, Read("058001000001", 3)]);

        var seen = new List<(int, string, DateTime)>();
        long n = db.StreamTagReads((r, tag, time) => seen.Add((r, tag, time)));

        Assert.Equal(2, n);
        Assert.Equal([(2, "0580017164f0", new DateTime(2026, 12, 6, 9, 0, 9)), (1, "058001000001", new DateTime(2026, 12, 6, 9, 0, 3))], seen);
    }

    [Fact]
    public void Sporculu_mesafe_ve_okumali_reader_silinmez()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("a.tcc"), "T", DataClass.Sim);
        var race = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var empty = db.SaveRace(new Race(0, "Boş", 2, 0, 1, null, 0));
        db.SaveAthletes([new Athlete(0, "1", "", "A", "B", race.Id, "", "", "", "", null)]);
        var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 1, 0));
        var used = db.SaveReader(new ReaderConfig(0, "R1", "sim", 0, point.Id, true));
        var unused = db.SaveReader(new ReaderConfig(0, "R2", "sim", 0, point.Id, true));
        db.AppendReads([Read("0580017164f0", 1, readerId: used.Id)]);

        Assert.False(db.DeleteRace(race.Id));
        Assert.True(db.DeleteRace(empty.Id));
        Assert.False(db.DeleteReader(used.Id));
        Assert.True(db.DeleteReader(unused.Id));
        Assert.False(db.DeletePoint(point.Id));
        Assert.Single(db.GetRaces());
        Assert.Single(db.GetReaders());
    }

    [Fact]
    public void Kapatilmadan_kopyalanan_dosya_cokme_sonrasi_gibi_acilir_ve_onaylanan_kayitlar_eksiksizdir()
    {
        using var dir = new TempDir();
        string path = dir.File("canli.tcc");
        var db = EventDatabase.Create(path, "Çökme", DataClass.Sim);
        long committed = 0;
        for (int batch = 0; batch < 20; batch++)
        {
            committed = db.AppendReads([.. Enumerable.Range(0, 250).Select(i => Read("0580017164f0", batch * 250 + i))]);
        }

        // Uygulama aniden kapanmış gibi: bağlantı açıkken veritabanı ve WAL dosyalarını kopyala.
        string crashDir = dir.File("cokme");
        Directory.CreateDirectory(crashDir);
        foreach (string file in Directory.GetFiles(dir.Path, "canli.tcc*"))
        {
            using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var dst = System.IO.File.Create(Path.Combine(crashDir, Path.GetFileName(file)));
            src.CopyTo(dst);
        }

        using (var recovered = EventDatabase.Open(Path.Combine(crashDir, "canli.tcc")))
        {
            Assert.Equal("ok", recovered.QuickCheck());
            Assert.Equal(5000, committed);
            Assert.Equal(committed, recovered.RawCount);
            Assert.Equal(committed, recovered.StreamTagReads((_, _, _) => { }));
        }
        db.Dispose();
    }

    [Fact]
    public void Yaris_dosyalari_veri_sinifina_gore_ayri_klasorlerde_tutulur()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.Path);
        string real = paths.NewEventPath("İstanbul: 2026?", DataClass.Real);
        string sim = paths.NewEventPath("İstanbul: 2026?", DataClass.Sim);
        Assert.NotEqual(Path.GetDirectoryName(real), Path.GetDirectoryName(sim));
        Assert.EndsWith(".tcc", real);

        using (EventDatabase.Create(real, "Gerçek", DataClass.Real))
        {
        }
        using (EventDatabase.Create(sim, "Deneme", DataClass.Sim))
        {
        }
        Assert.NotEqual(real, paths.NewEventPath("İstanbul: 2026?", DataClass.Real)); // aynı ad → yeni dosya adı

        var events = paths.ListEvents();
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.Name == "Gerçek" && e.DataClass == DataClass.Real);
        Assert.Contains(events, e => e.Name == "Deneme" && e.DataClass == DataClass.Sim);
    }
}

public class AppLogAndSettingsTests
{
    [Fact]
    public void Kayitlar_dosyaya_yazilir_ve_dinleyiciye_bildirilir()
    {
        using var dir = new TempDir();
        var log = new AppLog(Path.Combine(dir.Path, "kayitlar"));
        var seen = new List<LogEntry>();
        log.EntryAdded += seen.Add;

        log.Info("başladı");
        log.Warn("dikkat", "ayrıntı");
        log.Error("bağlantı koptu", new IOException("kablo"));

        Assert.Equal([LogLevel.Bilgi, LogLevel.Uyari, LogLevel.Hata], seen.Select(e => e.Level));
        string text = File.ReadAllText(Assert.Single(Directory.GetFiles(log.LogsDir)));
        Assert.Contains("[BILGI] başladı", text);
        Assert.Contains("[UYARI] dikkat | ayrıntı", text);
        Assert.Contains("[HATA] bağlantı koptu", text);
        Assert.Contains("kablo", text);
        Assert.Equal(3, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Varsayilan_ayarlar_dogru_ve_kaydedilip_okunabilir()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "alt", "ayarlar.json");

        var defaults = AppSettings.Load(path);
        Assert.Equal(("172.29.7.7", 10000, true, "tr", 60), (defaults.Host, defaults.Port, defaults.AutoReconnect, defaults.Language, defaults.TagCooldownSeconds));

        new AppSettings { Host = "10.0.0.5", Port = 10200, Language = "en", HiddenColumns = ["Club"], RightPanelVisible = false }.Save(path);
        var loaded = AppSettings.Load(path);
        Assert.Equal(("10.0.0.5", 10200, "en", false), (loaded.Host, loaded.Port, loaded.Language, loaded.RightPanelVisible));
        Assert.Equal(["Club"], loaded.HiddenColumns);
    }

    [Fact]
    public void Bozuk_ayar_dosyasi_varsayilana_doner()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "ayarlar.json");
        File.WriteAllText(path, "{ bozuk json");
        Assert.Equal("172.29.7.7", AppSettings.Load(path).Host);
    }
}
