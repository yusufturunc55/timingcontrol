using Microsoft.Data.Sqlite;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Storage.Tests;

public class SchemaMigrationTests
{
    [Fact]
    public void Sema_6_dosyasi_7_ye_yukseltilir_yaris_grubu_turundeki_mesafeler_gruba_donusur()
    {
        using var dir = new TempDir();
        string path = dir.File("s6.tcc");
        using (var db = EventDatabase.Create(path, "S6", DataClass.Real))
        {
            db.SaveRace(new Race(1, "Marathon", 1, 42195, 1, null, 0));
            db.SaveRace(new Race(2, "Elites", 2, 42195, 1, null, 0));
            db.SaveAthletes([
                new Athlete(0, "1", "058000000001", "Eren", "Elit", 2, "KEN", "", "E", "MPRO", null),
                new Athlete(0, "1001", "058000000002", "Ali", "Koş", 1, "TUR", "", "E", "E35-39", null),
            ]);
            var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 1, 0));
            db.SaveReader(new ReaderConfig(0, "R", "172.29.7.7", 10000, point.Id, true, RaceId: 2));
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, "058000000001", 0, 1, new DateTime(2026, 12, 6, 9, 40, 0)));
            db.AppendReads([new RawRead(1, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, 1)]);
        }
        // Dosyayı 0.6.3'ün (şema 6) haline çevir: races.kind var (Elites = yarış grubu türü), grup tablosu/sütunu yok.
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE races ADD COLUMN kind INTEGER NOT NULL DEFAULT 0; UPDATE races SET kind=1 WHERE id=2;
                ALTER TABLE athletes DROP COLUMN group_id; DROP TABLE race_groups;
                UPDATE meta SET value='6' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        Assert.Equal(["Marathon"], upgraded.GetRaces().Select(r => r.Name));
        var group = Assert.Single(upgraded.GetGroups());
        Assert.Equal("Elites", group.Name);
        var athletes = upgraded.GetAthletes();
        // Grubu korunur; parkur mesafesi bilinmediği için tahmin edilmez (0). Göğüs no ve chip aynen kalır.
        Assert.Equal(("1", "058000000001", 0, group.Id, "MPRO"), athletes.Where(a => a.Bib == "1").Select(a => (a.Bib, a.ChipId, a.RaceId, a.GroupId, a.AgeCategory)).Single());
        Assert.Equal((1, 0), athletes.Where(a => a.Bib == "1001").Select(a => (a.RaceId, a.GroupId)).Single());
        Assert.Equal(0, Assert.Single(upgraded.GetReaders()).RaceId);
        Assert.Equal(1, upgraded.RawCount);
        Assert.Equal("Elites", upgraded.GetSetting("migrated_groups"));
        Assert.Equal("ok", upgraded.QuickCheck());
    }

    [Fact]
    public void Yaris_grubu_silinince_sporcular_ve_parkur_mesafeleri_korunur()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("g.tcc"), "G", DataClass.Real);
        var race = db.SaveRace(new Race(0, "Marathon", 1, 42195, 1, null, 0));
        var elite = db.SaveGroup(new RaceGroup(0, "Elite", 1));
        var general = db.SaveGroup(new RaceGroup(0, "Genel", 2));
        db.SaveAthletes([
            new Athlete(0, "1", "058000000001", "A", "B", race.Id, "", "", "E", "MPRO", null, GroupId: elite.Id),
            new Athlete(0, "2", "058000000002", "C", "D", race.Id, "", "", "K", "K35-39", null, GroupId: general.Id),
        ]);
        Assert.Equal(1, db.DeleteGroupKeepAthletes(elite.Id));
        Assert.Equal(["Genel"], db.GetGroups().Select(g => g.Name));
        Assert.Equal([(race.Id, 0, "058000000001", "MPRO"), (race.Id, general.Id, "058000000002", "K35-39")],
            db.GetAthletes().Select(a => (a.RaceId, a.GroupId, a.ChipId, a.AgeCategory)));
    }

    [Fact]
    public void Mesafe_silinince_sporcular_atanmamis_olur_silinmez()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("d.tcc"), "D", DataClass.Real);
        var race = db.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        db.SaveAthletes([new Athlete(0, "1", "058000000001", "A", "B", race.Id, "", "", "", "", null), new Athlete(0, "2", "", "", "", race.Id, "", "", "", "", null)]);
        var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 1, 0));
        db.SaveReader(new ReaderConfig(0, "R", "172.29.7.7", 10000, point.Id, true, RaceId: race.Id));
        Assert.Equal(2, db.DeleteRaceKeepAthletes(race.Id));
        Assert.Empty(db.GetRaces());
        Assert.Equal([(0, "058000000001"), (0, "")], db.GetAthletes().Select(a => (a.RaceId, a.ChipId)));
        Assert.Equal(0, Assert.Single(db.GetReaders()).RaceId);
        Assert.Equal("ok", db.QuickCheck());
    }
    [Fact]
    public void Eski_surum_yaris_dosyasi_acilirken_yukseltilir_ve_veri_korunur()
    {
        using var dir = new TempDir();
        string path = dir.File("eski.tcc");
        using (var db = EventDatabase.Create(path, "Eski", DataClass.Real))
        {
            db.SaveRace(new Race(0, "10K", 1, 10000, 1, new DateTime(2026, 12, 6, 9, 0, 0), 0));
            var point = db.SavePoint(new TimingPoint(0, "Finish", PointKind.Finish, 2, 0));
            db.SaveReader(new ReaderConfig(0, "F1", "172.29.7.7", 10000, point.Id, true));
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, "0580017164f0", 0, 1, new DateTime(2026, 12, 6, 9, 40, 0)));
            db.AppendReads([new RawRead(1, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, 1)]);
        }

        // Dosyayı sürüm 0.2'nin (şema 1) haline geri çevir: yeni sütunları kaldır.
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE athletes DROP COLUMN group_id; DROP TABLE race_groups;
                ALTER TABLE races DROP COLUMN cooldown_seconds;
                ALTER TABLE points DROP COLUMN cooldown_seconds;
                ALTER TABLE readers DROP COLUMN device_id;
                ALTER TABLE readers DROP COLUMN stream_kind;
                ALTER TABLE readers DROP COLUMN auto_reconnect;
                ALTER TABLE readers DROP COLUMN connect_timeout_s;
                DROP TRIGGER tag_list_files_no_update;
                DROP TABLE tag_list_files;
                DROP INDEX ix_raw_reader;
                ALTER TABLE readers DROP COLUMN computer_name;
                ALTER TABLE readers DROP COLUMN computer_ip;
                ALTER TABLE readers DROP COLUMN race_id;
                ALTER TABLE athletes DROP COLUMN birth;
                DROP TRIGGER tag_list_entries_no_update; DROP TRIGGER tag_list_entries_no_delete; DROP TRIGGER tag_list_approvals_no_update;
                DROP TABLE tag_list_entries; DROP TABLE tag_list_approvals;
                UPDATE meta SET value='1' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }

        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        Assert.Equal(new Race(1, "10K", 1, 10000, 1, new DateTime(2026, 12, 6, 9, 0, 0), 0, 0), Assert.Single(upgraded.GetRaces()));
        Assert.Equal(new ReaderConfig(1, "F1", "172.29.7.7", 10000, 1, true, "", 0, true, 5), Assert.Single(upgraded.GetReaders()));
        Assert.Equal(1, upgraded.RawCount);
        Assert.Equal("ok", upgraded.QuickCheck());

        // Yükseltme sonrası yeni alanlar yazılıp okunabilir.
        upgraded.SaveReader(new ReaderConfig(1, "F1", "172.29.7.7", 10200, 1, true, "SN-123", 1, false, 12));
        upgraded.SavePoint(new TimingPoint(1, "Finish", PointKind.Finish, 2, 0, 90));
        Assert.Equal(new ReaderConfig(1, "F1", "172.29.7.7", 10200, 1, true, "SN-123", 1, false, 12), Assert.Single(upgraded.GetReaders()));
        Assert.Equal(90, Assert.Single(upgraded.GetPoints()).CooldownSeconds);

        // Revizyon 02 alanları: bilgisayar adı/IP ve atanan yarış.
        var withPc = new ReaderConfig(1, "F1", "172.29.7.7", 10200, 1, true, "SN-123", 1, false, 12, "SAHA-PC-1", "192.168.1.20", 1);
        upgraded.SaveReader(withPc);
        Assert.Equal(withPc, Assert.Single(upgraded.GetReaders()));
    }

    [Fact]
    public void Reader_bazli_son_okumalar_ve_sayac_ham_kayitlardan_gelir()
    {
        using var dir = new TempDir();
        using var db = EventDatabase.Create(dir.File("r.tcc"), "R", DataClass.Real);
        var rows = new List<RawRead>();
        for (int i = 0; i < 5; i++)
        {
            var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, "05800171640" + i, 0, 1, new DateTime(2026, 12, 6, 9, 40, i)));
            rows.Add(new RawRead(i < 3 ? 1 : 2, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId.ToLowerInvariant(), p.Tag.ReaderTime, null, DateTime.UtcNow, i));
        }
        db.AppendReads(rows);
        Assert.Equal(3, db.CountTagReadsForReader(1));
        Assert.Equal(2, db.CountTagReadsForReader(2));
        var latest = db.LatestTagReadsForReader(1, 2);
        Assert.Equal(["058001716402", "058001716401"], latest.Select(r => r.TagId));
    }

    [Fact]
    public void Daha_yeni_semali_dosya_acilmaz()
    {
        using var dir = new TempDir();
        string path = dir.File("yeni.tcc");
        using (EventDatabase.Create(path, "Yeni", DataClass.Sim))
        {
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "UPDATE meta SET value='99' WHERE key='schema_version';";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidOperationException>(() => EventDatabase.Open(path));
    }
}

public class BackupTests
{
    private static RawRead Read(int second)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, "0580017164f0", 0, 1, new DateTime(2026, 12, 6, 9, 0, 0).AddSeconds(second)));
        return new RawRead(1, Guid.Empty, p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, second);
    }

    [Fact]
    public void Acik_veritabaninin_yedegi_tutarlidir_ve_kaynak_calismaya_devam_eder()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.Path);
        using var db = EventDatabase.Create(paths.NewEventPath("Maraton", DataClass.Real), "Maraton", DataClass.Real);
        db.AppendReads([.. Enumerable.Range(0, 500).Select(Read)]);

        string backup = BackupManager.Create(db, paths.DefaultBackupDir, new DateTime(2026, 12, 6, 10, 0, 0));
        db.AppendReads([Read(999)]); // yedekten sonra kayıt sürüyor

        Assert.Equal(501, db.RawCount);
        Assert.EndsWith("Maraton_REAL_20261206_100000.tcc", backup);
        using var copy = EventDatabase.Open(backup);
        Assert.Equal(500, copy.RawCount);
        Assert.Equal(("Maraton", DataClass.Real, "ok"), (copy.Name, copy.DataClass, copy.QuickCheck()));
        Assert.Throws<IOException>(() => db.BackupTo(backup)); // var olan yedeğin üzerine yazılmaz
    }

    [Fact]
    public void Geri_yukleme_yeni_dosya_olusturur_ve_var_olan_yarisa_dokunmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.Path);
        string original = paths.NewEventPath("Deneme", DataClass.Sim);
        string backup;
        using (var db = EventDatabase.Create(original, "Deneme", DataClass.Sim))
        {
            db.AppendReads([Read(1), Read(2)]);
            backup = BackupManager.Create(db, paths.DefaultBackupDir, DateTime.Now);
            db.AppendReads([Read(3)]);
        }

        string restored = BackupManager.Restore(backup, paths);

        Assert.NotEqual(original, restored);
        // Simülasyon yedeği simülasyon klasörüne geri yüklenir; gerçek yarış klasörüne asla.
        // Revizyon 21: kendi yarış klasörüne (simülasyon kökü).
        Assert.StartsWith(paths.SimRacesRoot, restored, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(RaceFolder.DbFileName, Path.GetFileName(restored));
        using var a = EventDatabase.Open(original);
        using var b = EventDatabase.Open(restored);
        Assert.Equal(3, a.RawCount);
        Assert.Equal(2, b.RawCount);
        Assert.Equal(DataClass.Sim, b.DataClass);
        Assert.Throws<InvalidDataException>(() => BackupManager.Restore(Path.Combine(dir.Path, "yok.tcc"), paths));
    }

    [Fact]
    public void Eski_yedekler_seyreltilir_baska_yarisin_yedeklerine_dokunulmaz()
    {
        using var dir = new TempDir();
        var paths = new DataPaths(dir.Path);
        using var db = EventDatabase.Create(paths.NewEventPath("A", DataClass.Real), "A", DataClass.Real);
        using var other = EventDatabase.Create(paths.NewEventPath("B", DataClass.Real), "B", DataClass.Real);
        string backupDir = paths.DefaultBackupDir;
        var t = new DateTime(2026, 12, 6, 10, 0, 0);
        for (int i = 0; i < 6; i++) BackupManager.Create(db, backupDir, t.AddMinutes(i));
        string otherBackup = BackupManager.Create(other, backupDir, t);

        int deleted = BackupManager.Prune(db, backupDir, keep: 2);

        Assert.Equal(4, deleted);
        var left = Directory.GetFiles(backupDir, "A_REAL_*").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["A_REAL_20261206_100400.tcc", "A_REAL_20261206_100500.tcc"], left);
        Assert.True(File.Exists(otherBackup));
        Assert.True(BackupManager.FolderSize(backupDir) > 0);
    }
}

public class AppSettingsTests
{
    [Fact]
    public void Varsayilanlar_istenen_degerlerdedir()
    {
        var s = new AppSettings();
        Assert.Equal(("172.29.7.7", 10000), (s.Host, s.Port));
        Assert.Equal((25, 60, 3), (s.LiveViewItems, s.TagCooldownSeconds, s.TagThreads));
        Assert.Equal(("tr", "dark", true, true), (s.Language, s.Theme, s.Use24Hour, s.DisplayGender));
        Assert.False(s.ReadOnly || s.LoadStrict || s.AutoClearLiveView || s.AutoBackup);
    }

    [Fact]
    public void Tum_ayarlar_kaydedilip_ayni_sekilde_okunur_ve_kurulum_kimligi_sabit_kalir()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        var first = AppSettings.Load(path);
        Assert.Equal(36, first.InstallationId.Length);
        first.BaseFolder = @"D:\Timing";
        first.LiveViewItems = 80;
        first.TagCooldownSeconds = 45;
        first.TagThreads = 6;
        first.ReadOnly = true;
        first.LoadStrict = true;
        first.Use24Hour = false;
        first.DateFormat = "yyyy-MM-dd";
        first.GunDecimals = 0;
        first.Theme = "light";
        first.UiScalePercent = 120;
        first.RowHeight = 30;
        first.HiddenColumns = ["Club", "Age"];
        first.StatusColors = "colorblind";
        first.CompanyName = "Şirket A.Ş.";
        first.TemplateFinish = "Merhaba {ad}";
        first.AutoBackup = true;
        first.BackupIntervalMinutes = 3;
        first.WindowLeft = -1200.5;
        first.Save(path);

        var second = AppSettings.Load(path);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first), System.Text.Json.JsonSerializer.Serialize(second));
        Assert.Equal(first.InstallationId, second.InstallationId);
        Assert.False(File.Exists(path + ".tmp"));

        var clone = second.Clone();
        clone.LiveViewItems = 10;
        clone.HiddenColumns.Add("X");
        Assert.Equal(80, second.LiveViewItems);       // kopya, asıl ayarları etkilemez (taslak / iptal)
        Assert.Equal(2, second.HiddenColumns.Count);
    }

    [Fact]
    public void Sinir_disi_degerler_guvenli_araliga_cekilir()
    {
        using var dir = new TempDir();
        string path = dir.File("ayarlar.json");
        File.WriteAllText(path, """
            { "LiveViewItems": 100000, "TagCooldownSeconds": 0, "TagThreads": 500, "Port": 99999, "Language": "xx", "Theme": "pembe",
              "DateFormat": "'; DROP", "ClockDecimals": 9, "RowHeight": 1, "UiScalePercent": 1000, "BackupIntervalMinutes": 0, "ConnectTimeoutSeconds": -5 }
            """);
        var s = AppSettings.Load(path);
        Assert.Equal((500, 1, 16, 65535), (s.LiveViewItems, s.TagCooldownSeconds, s.TagThreads, s.Port));
        Assert.Equal(("tr", "dark", "dd.MM.yyyy"), (s.Language, s.Theme, s.DateFormat));
        Assert.Equal((2, 18, 150, 1, 1), (s.ClockDecimals, s.RowHeight, s.UiScalePercent, s.BackupIntervalMinutes, s.ConnectTimeoutSeconds));
    }

    [Fact]
    public void Ayar_dosyasinda_parola_ya_da_anahtar_alani_yoktur()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new AppSettings());
        foreach (string word in new[] { "password", "parola", "secret", "apikey", "api_key", "token" })
        {
            Assert.DoesNotContain(word, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Ana_veri_klasoru_yaris_ve_yedek_yollarini_degistirir_ayar_ve_kayit_yolunu_degistirmez()
    {
        var standard = new DataPaths(@"C:\ayar");
        var custom = new DataPaths(@"C:\ayar", @"D:\veri");
        Assert.Equal(@"C:\ayar\ayarlar.json", custom.SettingsPath);
        Assert.Equal(@"C:\ayar\kayitlar", custom.LogsDir);
        Assert.Equal(@"D:\veri\yarislar\gercek", custom.EventsDir(DataClass.Real));
        Assert.Equal(@"D:\veri\yedekler", custom.DefaultBackupDir);
        Assert.Equal(@"C:\ayar\yarislar\gercek", standard.EventsDir(DataClass.Real));
        Assert.NotNull(DataPaths.CheckWritableFolder("goreli\\yol"));
    }

    [Fact]
    public void Yazilabilir_klasor_denetimi()
    {
        using var dir = new TempDir();
        Assert.Null(DataPaths.CheckWritableFolder(Path.Combine(dir.Path, "yeni", "alt")));
        Assert.Empty(Directory.GetFiles(Path.Combine(dir.Path, "yeni", "alt"))); // deneme dosyası silinmiş
    }

    [Fact]
    public void Mesaj_sablonu_alanlari_doldurur_ve_bilinmeyen_alani_bildirir()
    {
        var values = new Dictionary<string, string> { ["ad"] = "Ayşe", ["sure"] = "0:48:21", ["sira"] = "12" };
        Assert.Equal("Tebrikler Ayşe! Süre 0:48:21, sıra 12. {olmayan}",
            MessageTemplate.Render("Tebrikler {ad}! Süre {SURE}, sıra {sira}. {olmayan}", values));
        Assert.Equal(["olmayan"], MessageTemplate.UnknownFields("{ad} {olmayan} {chip_sure}"));
        Assert.Empty(MessageTemplate.UnknownFields(AppSettings.DefaultTemplateFinish + AppSettings.DefaultTemplateSplit + AppSettings.DefaultTemplateResult));
    }
}
