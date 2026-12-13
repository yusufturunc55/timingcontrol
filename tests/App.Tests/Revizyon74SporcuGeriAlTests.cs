using System.Text;
using Microsoft.Data.Sqlite;
using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 74: sporcu bilgileri (ülke listesi, e-posta, telefon, şehir, ilçe, ek bilgiler), Manuel Derece Ekle (START / FINISH + metre oranlı
/// tahmini ara geçiş) ve kalıcı Geri Al. SENTETİK yarış (gerçek yarış verisi yok).
/// Kurgu: 10K (Start 0 · CP1 3000 m · CP2 6000 m · Finish 10000 m), resmi start 23:30 (gece yarısını aşan yarış).
/// </summary>
public class Revizyon74SporcuGeriAlTests
{
    private static readonly DateTime Gun = new(2026, 12, 12, 23, 30, 0);
    private long _seq;
    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required Race K10;
        public required Dictionary<string, int> Reader;
        public required Dictionary<string, TimingPoint> Point;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }

        public async Task ReopenAsync()
        {
            await Rt.DisposeAsync();
            Rt = EventRuntime.Open(Path, new AppLog(Dir.File("log2")), Quiet);
        }
    }

    private Setup Create()
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 74 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        var point = rt.Engine.GetCourseLayout(k10.Id).ToDictionary(p => p.Name);
        var reader = new Dictionary<string, int>();
        int port = 12500;
        foreach (var (name, p) in point) reader[name] = rt.SaveReader(new ReaderConfig(0, name, "127.0.0.1", port++, p.Id, true)).Config.Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 6).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad", "10K", i % 2 == 0 ? "GER" : "TUR", "", "E", "30-34"))]);
        rt.SetGun(k10.Id, Gun, "test");
        return new Setup { Dir = dir, Rt = rt, Path = path, K10 = rt.Engine.Races.Single(), Reader = reader, Point = point };
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });
    private static Athlete Bib(Setup s, string bib) => s.Rt.Engine.Athletes.Single(a => a.Bib == bib);

    private static AthleteSheetResult Sheet(string csv, out Dictionary<AthleteField, int> cols)
    {
        var data = TabularReader.Read(Encoding.UTF8.GetBytes(csv));
        cols = AthleteSheet.SuggestColumns(data.FirstNonBlank!.Cells);
        return AthleteSheet.Parse(data, true, cols);
    }

    // ------------------------------------------------------------------ 1) StartList: iletişim, konum, ek alanlar

    [Fact]
    public void StartList_eposta_telefon_sehir_ilce_ve_ek_sutunlar_aktarilir_bastaki_sifir_korunur()
    {
        var sheet = Sheet("Bib;Ad;Soyad;Ülke;E-mail;GSM;City;İlçe;Tişört Bedeni;Sponsor Kodu\n" +
                          "1;Ali;Kaya;TUR;ali@example.com;05321234567;İstanbul;Kadıköy;L;S-01\n" +
                          "2;Eva;Berg;GER;;+49 151 0000;Berlin;;M;\n", out var cols);
        Assert.Equal(4, cols[AthleteField.Email]);
        Assert.Equal(5, cols[AthleteField.Phone]);
        Assert.Equal(6, cols[AthleteField.City]);
        Assert.Equal(7, cols[AthleteField.Town]);
        var a = sheet.Rows[0];
        Assert.Equal("ali@example.com", a.Email);
        Assert.Equal("05321234567", a.Phone);          // metin: baştaki 0 korunur
        Assert.Equal("İstanbul", a.City);
        Assert.Equal("Kadıköy", a.Town);
        Assert.Equal([new("Tişört Bedeni", "L"), new("Sponsor Kodu", "S-01")], AthleteExtras.Parse(a.Extra));
        Assert.Equal("+49 151 0000", sheet.Rows[1].Phone); // uluslararası kod korunur
        Assert.Equal("", sheet.Rows[1].Email);              // sütun var, hücre boş
        Assert.Equal([new("Tişört Bedeni", "M")], AthleteExtras.Parse(sheet.Rows[1].Extra));
    }

    [Theory]
    [InlineData("Email", "Phone")]
    [InlineData("E-posta", "Telefon")]
    [InlineData("Mail", "Mobile")]
    [InlineData("E-Mail", "Cep Telefonu")]
    public void StartList_sutun_adlari_taninir(string mail, string phone)
    {
        Sheet($"Bib;{mail};{phone}\n1;a@b.co;0555\n", out var cols);
        Assert.Equal(1, cols[AthleteField.Email]);
        Assert.Equal(2, cols[AthleteField.Phone]);
    }

    [Fact]
    public void Belirsiz_telefon_sutunu_tahmin_edilmez_ve_eksik_bilgi_bos_kalir()
    {
        var sheet = Sheet("Bib;Telefon;Cep Telefonu;Ad\n1;0212;0532;Ali\n", out var cols);
        Assert.False(cols.ContainsKey(AthleteField.Phone)); // iki aday sütun → kullanıcı seçer
        Assert.False(cols.ContainsKey(AthleteField.Email));
        Assert.Null(sheet.Rows[0].Phone);                    // sütun eşleştirilmedi
        Assert.Null(sheet.Rows[0].Email);
        // Eşleştirilmeyen iki telefon sütunu kaybolmaz: Ek Bilgiler.
        Assert.Equal([new("Telefon", "0212"), new("Cep Telefonu", "0532")], AthleteExtras.Parse(sheet.Rows[0].Extra));
    }

    [Fact]
    public async Task Eslestirme_yeni_alanlari_kaydeder_sutunu_olmayan_guncelleme_mevcut_degeri_korur()
    {
        await using var s = Create();
        var rt = s.Rt;
        var first = Sheet("Bib;Ad;Soyad;Mesafe;Ülke;Email;Telefon;Şehir;İlçe\n1;Ali;Kaya;10K;TUR;ali@example.com;05321234567;İstanbul;Kadıköy\n7;Yeni;Kişi;10K;KEN;;;;\n", out _);
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(first.Rows));
        Assert.Equal(("ali@example.com", "05321234567", "İstanbul", "Kadıköy"), (Bib(s, "1").Email, Bib(s, "1").Phone, Bib(s, "1").City, Bib(s, "1").Town));
        Assert.Equal(("", "", "", ""), (Bib(s, "7").Email, Bib(s, "7").Phone, Bib(s, "7").City, Bib(s, "7").Town));
        // Ülke listesi StartList'ten dinamik: yalnızca yarıştaki değerler, alfabetik, biçim korunur.
        Assert.Equal(["GER", "KEN", "TUR"], rt.CountryOptions());

        // İletişim sütunu olmayan yeni liste: mevcut e-posta / telefon silinmez; yeni ülke listeye girer.
        var second = Sheet("Bib;Ad;Soyad;Mesafe;Ülke\n1;Ali;Kaya;10K;ETH\n", out _);
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(second.Rows));
        Assert.Equal("ali@example.com", Bib(s, "1").Email);
        Assert.Equal("05321234567", Bib(s, "1").Phone);
        Assert.Contains("ETH", rt.CountryOptions());

        await s.ReopenAsync();
        var a = s.Rt.Engine.Athletes.Single(x => x.Bib == "1");
        Assert.Equal(("ali@example.com", "05321234567", "İstanbul", "Kadıköy", "ETH"), (a.Email, a.Phone, a.City, a.Town, a.Country));
    }

    // ------------------------------------------------------------------ 2) eski yarış veritabanı

    [Fact]
    public void Eski_sema_15_yaris_veri_kaybi_olmadan_yukseltilir()
    {
        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        using (var db = EventDatabase.Create(path, "Eski Yarış", DataClass.Real))
        {
            db.SaveAthletes([new Athlete(0, "42", Chip(42), "Ayşe", "Yılmaz", 0, "TUR", "Kulüp", "K", "35-39", null, "1990")]);
        }
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE athletes DROP COLUMN email; ALTER TABLE athletes DROP COLUMN phone; ALTER TABLE athletes DROP COLUMN city;
                ALTER TABLE athletes DROP COLUMN town; ALTER TABLE athletes DROP COLUMN extra_json;
                DROP TRIGGER undo_history_no_delete; DROP TRIGGER undo_history_fixed; DROP TABLE undo_history;
                UPDATE meta SET value='15' WHERE key='schema_version';
                """;
            cmd.ExecuteNonQuery();
        }
        using var upgraded = EventDatabase.Open(path);
        Assert.Equal(EventDatabase.SchemaVersion.ToString(), upgraded.GetSetting("schema_version"));
        var a = Assert.Single(upgraded.GetAthletes());
        Assert.Equal(("42", "Ayşe", "Yılmaz", "TUR", "1990"), (a.Bib, a.FirstName, a.LastName, a.Country, a.BirthDate));
        Assert.Equal(("", "", "", "", ""), (a.Email, a.Phone, a.City, a.Town, a.Extra));
        Assert.Empty(upgraded.GetUndoHistory());
    }

    // ------------------------------------------------------------------ 3) sporcu düzenleme + geri al (kalıcı)

    [Fact]
    public async Task Sporcu_bilgisi_kaydedilir_geri_alinir_gecmis_yeniden_acilista_korunur()
    {
        await using var s = Create();
        var a = Bib(s, "3");
        s.Rt.SaveAthlete(a with { Country = "KEN", Email = "x@y.org", Phone = "+90 532 000 00 00", City = "İzmir", Town = "Konak", Bib = "33", ChipId = Chip(333) });
        s.Rt.SaveAthlete(Bib(s, "33") with { StatusOverride = AthleteStatus.Dnf });
        Assert.Equal(2, s.Rt.Db.GetUndoHistory().Count);

        await s.ReopenAsync();   // geçmiş YBT.db'de: program kapanıp açılınca kaybolmaz
        var rt = s.Rt;
        Assert.Contains("durum Normal → DNF", rt.NextUndo()!.Description);
        Assert.True(rt.UndoLast().Done);
        Assert.Null(Bib(s, "33").StatusOverride);
        Assert.Contains("ülke TUR → KEN", rt.NextUndo()!.Description);
        Assert.True(rt.UndoLast().Done);
        Assert.Equal(a, Bib(s, "3"));               // bütün alanlar önceki hali (göğüs no, chip, ülke, iletişim)
        Assert.Null(rt.NextUndo());
        Assert.False(rt.UndoLast().Done);
        Assert.All(rt.Db.GetUndoHistory(), e => Assert.True(e.Undone));
    }

    [Fact]
    public async Task Toplu_duzenleme_tek_islemde_geri_alinir_sonradan_degisen_kayitin_uzerine_yazilmaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        var before = rt.Engine.Athletes.ToList();
        Assert.Equal(6, rt.SaveAthletesBulk([.. before.Select(a => a with { StatusOverride = AthleteStatus.Dns })], "Toplu durum: DNS"));
        Assert.Single(rt.Db.GetUndoHistory());
        Assert.All(rt.Engine.Athletes, a => Assert.Equal(AthleteStatus.Dns, a.StatusOverride));
        Assert.Equal(1, rt.AssignGroup([Bib(s, "2").Id], rt.SaveGroup(new RaceGroup(0, "Elit", 1)).Id));

        // Sırayla: önce grup ataması, sonra toplu durum (tek kayıt).
        Assert.True(rt.UndoLast().Done);
        Assert.True(rt.UndoLast().Done);
        Assert.Equal(before, rt.Engine.Athletes.ToList());

        // Sonradan başka yoldan değişen sporcu varsa geri alma reddedilir, hiçbir şey değişmez.
        rt.SaveAthletesBulk([.. rt.Engine.Athletes.Select(a => a with { StatusOverride = AthleteStatus.Dnf })], "Toplu durum: DNF");
        var undoId = rt.Db.GetUndoHistory().Last().Id;
        rt.ApplyAthleteMatch(rt.PlanAthleteMatch(Sheet("Bib;Ad;Soyad\n4;Değişti;Soyad\n", out _).Rows));   // içe aktarma (geri alma kaydı yok)
        var snapshot = rt.Engine.Athletes.ToList();
        var r = rt.UndoLast();
        Assert.False(r.Done);
        Assert.Contains("4", r.Message);
        Assert.Equal(snapshot, rt.Engine.Athletes.ToList());
        Assert.False(rt.Db.GetUndoHistory().Single(e => e.Id == undoId).Undone);
    }

    // ------------------------------------------------------------------ 4) Manuel Derece Ekle

    [Fact]
    public void Ara_derece_metre_oranli_hesaplanir_gece_yarisi_ve_kesirli_saniye_korunur()
    {
        Assert.True(ManualDegreePlanner.TryParse("00:41:07.125", Gun, out var t));
        Assert.Equal(new DateTime(2026, 12, 13, 0, 41, 7, 125), t);    // 23:30 starttan sonra → ertesi gün
        Assert.True(ManualDegreePlanner.TryParse("13.12.2026 00:41:07.1234567", Gun, out var t2));
        Assert.Equal(new DateTime(2026, 12, 13, 0, 41, 7).AddTicks(1234567), t2);
        Assert.False(ManualDegreePlanner.TryParse("25:00", Gun, out _));
    }

    [Fact]
    public async Task Manuel_derece_ekle_start_finish_ve_tahmini_ara_gecis_tek_islem_gercek_chip_korunur_geri_alinir()
    {
        await using var s = Create();
        var rt = s.Rt;
        // 5 numaranın yalnızca CP1 gerçek chip geçişi var (gece yarısından sonra).
        rt.Db.AppendReads([Raw(s.Reader["CP1"], Chip(5), Gun.AddMinutes(15).AddMilliseconds(250))]);
        rt.Rebuild();
        long raw = RawCount(rt);
        var gunBefore = rt.Engine.GetOfficialStart(Bib(s, "5").Id);
        var sheet = rt.GetManualSheet("5", out string err)!;
        Assert.True(sheet is not null, err);
        DateTime start = Gun.AddSeconds(20), finish = Gun.AddMinutes(55);  // 00:25:00 ertesi gün (Revizyon 76: manuel derece tam saniye)

        var plan = rt.PlanManualDegree(sheet, start, finish, null);
        Assert.False(plan.HasErrors, string.Join(" | ", plan.Issues.Select(i => i.Message)));
        Assert.Equal([DegreeSource.Manual, DegreeSource.Chip, DegreeSource.Estimated, DegreeSource.Manual], plan.Rows.Select(r => r.Source));
        // CP2 (6000 m) gerçek CP1 (3000 m) ile FINISH (10000 m) arasında metre oranıyla: CP1 + (F − CP1) · 3/7.
        var cp1 = plan.Rows[1].Time!.Value;
        Assert.Equal(cp1.Ticks + (long)Math.Round((finish.Ticks - cp1.Ticks) * (3000.0 / 7000.0)), plan.Rows[2].Time!.Value.Ticks);
        Assert.Equal(finish - start, plan.Total);

        // Elle değiştirilen ara zaman "Manuel" olur.
        var edited = rt.PlanManualDegree(sheet, start, finish, new Dictionary<int, DateTime> { [2] = Gun.AddMinutes(33) });
        Assert.Equal(DegreeSource.Manual, edited.Rows[2].Source);
        // Kronolojik sıra: CP1'den önce bir CP2 reddedilir.
        Assert.True(rt.PlanManualDegree(sheet, start, finish, new Dictionary<int, DateTime> { [2] = Gun.AddMinutes(10) }).HasErrors);

        // Neden zorunlu; Vazgeç = hiçbir şey yazılmaz.
        Assert.False(rt.SaveManualDegree(new ManualDegreeRequest("5", start, finish, new Dictionary<int, DateTime>(), "Kamera", "", false)).Saved);
        Assert.Empty(rt.Db.GetUndoHistory());

        var res = rt.SaveManualDegree(new ManualDegreeRequest("5", start, finish, new Dictionary<int, DateTime>(), "Kamera kaydı", "Reader arızası", true));
        Assert.True(res.Saved, res.Message);
        var undo = Assert.Single(rt.Db.GetUndoHistory());
        Assert.Equal(UndoKinds.Passes, undo.Kind);
        Assert.Equal(res.OperationId, undo.OperationId);
        var result = rt.Engine.GetResult(Bib(s, "5").Id)!;
        Assert.Equal(finish - Gun, result.GunTime);                           // Gun Time: resmi starttan
        Assert.Equal(finish - start, result.MatTime);                         // Mat Time: manuel start matından
        Assert.Equal(gunBefore, rt.Engine.GetOfficialStart(Bib(s, "5").Id));   // resmi Gun Start değişmedi
        var est = Assert.Single(rt.Db.GetEstimates(activeOnly: true));
        Assert.Equal(s.Point["CP2"].Id, est.PointId);
        Assert.Equal(res.OperationId, est.OperationId);
        Assert.Equal(raw, RawCount(rt));                                      // ham chip okumaları değişmedi
        var after = rt.GetManualSheet("5", out _)!;
        Assert.Equal([PassSource.Manual, PassSource.Real, PassSource.Estimated, PassSource.Manual], after.Rows.Select(r => r.Source));

        // Program yeniden açılınca kayıtlar ve geri alma geçmişi durur; tek Geri Al START + ara + FINISH'in hepsini geri alır.
        await s.ReopenAsync();
        rt = s.Rt;
        Assert.True(rt.UndoLast().Done);
        Assert.Empty(rt.Db.GetEstimates(activeOnly: true));
        Assert.Null(rt.Engine.GetResult(Bib(s, "5").Id)!.GunTime);
        Assert.Equal([PassSource.Missing, PassSource.Real, PassSource.Missing, PassSource.Missing], rt.GetManualSheet("5", out _)!.Rows.Select(r => r.Source));
        Assert.Equal(raw, RawCount(rt));
    }

    [Fact]
    public async Task Gercek_chip_gelince_tahmin_yerine_gercek_kullanilir_canli_veri_sirasinda_geri_alma_ham_okumaya_dokunmaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        DateTime start = Gun.AddSeconds(15), finish = Gun.AddMinutes(50);
        Assert.True(rt.SaveManualDegree(new ManualDegreeRequest("6", start, finish, new Dictionary<int, DateTime>(), "Kamera kaydı", "Reader arızası", true)).Saved);
        Assert.Equal(2, rt.Db.GetEstimates(activeOnly: true).Count);   // CP1 ve CP2 tahmini
        // Sonradan gerçek CP2 okuması gelir (canlı veri gibi): tahmin geçmişe alınır, gerçek geçiş kullanılır.
        var real = Gun.AddMinutes(29);
        rt.Db.AppendReads([Raw(s.Reader["CP2"], Chip(6), real)]);
        rt.Rebuild();
        rt.Assistant.CheckRealData();
        Assert.DoesNotContain(rt.Db.GetEstimates(activeOnly: true), e => e.PointId == s.Point["CP2"].Id);
        Assert.Equal(PassSource.Real, rt.GetManualSheet("6", out _)!.Rows[2].Source);
        long raw = RawCount(rt);

        Assert.True(rt.UndoLast().Done);   // manuel START / FINISH ve kalan tahmin geri alınır
        Assert.Equal(raw, RawCount(rt));    // ham okuma silinmedi
        var rows = rt.GetManualSheet("6", out _)!.Rows;
        Assert.Equal(PassSource.Real, rows[2].Source);       // gerçek CP2 korunur
        Assert.Equal(real, rows[2].Time);
        Assert.Equal(PassSource.Missing, rows[3].Source);
    }

    // ------------------------------------------------------------------ 5) kişisel veriler açık sonuçlarda yok

    [Fact]
    public async Task Eposta_ve_telefon_sonuc_ciktilarina_yazilmaz()
    {
        await using var s = Create();
        var rt = s.Rt;
        rt.SaveAthlete(Bib(s, "1") with { Email = "gizli.adres@example.com", Phone = "05329998877", City = "Bursa", Town = "Nilüfer" });
        string csv = s.Dir.File("sonuc.csv"), xlsx = s.Dir.File("sonuc.xlsx");
        rt.ExportResultsCsv(csv);
        var ids = ResultExporter.SelectAthletes(rt, new ExportRequest(ExportScope.All));
        ResultExporter.WriteXlsx(rt, xlsx, ids);
        string table = string.Join("\n", ResultExporter.BuildTable(rt, ids).Sections.SelectMany(x => x.Rows).Select(r => string.Join(";", r)));
        foreach (string text in new[] { File.ReadAllText(csv), table, RaceFiles.Contestants(rt), Encoding.UTF8.GetString(File.ReadAllBytes(xlsx)) })
        {
            Assert.DoesNotContain("gizli.adres", text);
            Assert.DoesNotContain("05329998877", text);
        }
    }
}
