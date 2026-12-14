using Timing.App;
using Timing.App.Manual;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 80: Geri Al onay mekanizmasının servis tarafı — önizleme (işlem açıklaması, sporcu, şu anki / geri yüklenecek değer, işlem zamanı,
/// kayıt sayıları, otomatik yeniden hesaplanan ara dereceler), önizlemenin hiçbir şey yazmaması (Vazgeç), onayda yeniden doğrulama (pencere
/// açıkken kayıt değiştiyse / yeni veri geldiyse işlem yapılmaz), engeller ve ham chip okumalarının korunması. SENTETİK yarış.
/// Kurgu: 10K (Start 0 · CP1 3000 m · CP2 6000 m · Finish 10000 m), resmi start 09:00.
/// </summary>
public class Revizyon80GeriAlOnayTests
{
    private static readonly DateTime Gun = new(2026, 12, 14, 9, 0, 0);
    private long _seq;
    private static RuntimeOptions Quiet => new() { FolderServices = false };
    private static string Chip(int n) => "0580" + n.ToString("D8");

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required Dictionary<string, int> Reader;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private Setup Create()
    {
        var dir = new TempDir();
        var rt = TestEvents.CreateNew(dir.File(RaceFolder.DbFileName), "Revizyon 80 Test Koşusu", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        var k10 = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        var finish = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "CP1", PointKind.Checkpoint, 3000),
            new CourseEditItem(0, "CP2", PointKind.Checkpoint, 6000), new CourseEditItem(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        var reader = new Dictionary<string, int>();
        int port = 12900;
        foreach (var p in rt.Engine.GetCourseLayout(k10.Id)) reader[p.Name] = rt.SaveReader(new ReaderConfig(0, p.Name, "127.0.0.1", port++, p.Id, true)).Config.Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 4).Select(i => new ImportedAthlete(i.ToString(), Chip(i), "Ad" + i, "Soyad" + i, "10K", "TUR", "", "E", "30-34"))]);
        rt.SetGun(k10.Id, Gun, "test");
        rt.Db.AppendReads([
            Raw(reader[start.Name], Chip(1), Gun.AddSeconds(30)), Raw(reader["CP1"], Chip(1), Gun.AddMinutes(15)),
            Raw(reader["CP2"], Chip(1), Gun.AddMinutes(30)), Raw(reader[finish.Name], Chip(1), Gun.AddMinutes(51)),
        ]);
        rt.Rebuild();
        return new Setup { Dir = dir, Rt = rt, Reader = reader };
    }

    private RawRead Raw(int readerId, string chip, DateTime at)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, at));
        return new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Interlocked.Increment(ref _seq));
    }

    private static long RawCount(EventRuntime rt) => rt.Db.StreamTagReads((_, _, _) => { });
    private static Athlete Bib(EventRuntime rt, string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib);

    [Fact]
    public async Task Sporcu_degisikligi_onizlemesi_sporcu_sanki_ve_onceki_degeri_gosterir_kisisel_veriyi_gizler()
    {
        await using var s = Create();
        var rt = s.Rt;
        var before = Bib(rt, "2");
        var changed = rt.SaveAthlete(before with { Country = "GER", Email = "gizli.adres@example.com", Phone = "+90 555 111 22 33" });
        var p = rt.PreviewNextUndo()!;
        Assert.NotNull(p);
        Assert.True(p.UndoId > 0);
        Assert.True(p.CanUndo);
        Assert.Equal(1, p.Athletes);
        Assert.Equal(1, p.Records);
        Assert.Equal(0, p.Recalculated);
        Assert.InRange((DateTime.UtcNow - p.AtUtc).TotalMinutes, 0, 5);   // işlem zamanı
        Assert.Contains("2", p.Description);
        var country = p.Items.Single(i => i.What == "Ülke");
        Assert.Equal(("2", "Ad2 Soyad2", "GER", "TUR"), (country.Bib, country.Name, country.Current, country.Previous));
        Assert.Contains(p.Items, i => i.What == "E-posta");
        Assert.Contains(p.Items, i => i.What == "Telefon");
        // Kişisel veri hiçbir alanda yok.
        string all = p.Description + string.Join("|", p.Items.Select(i => i.Bib + i.Name + i.What + i.Current + i.Previous));
        Assert.DoesNotContain("gizli.adres", all);
        Assert.DoesNotContain("555", all);

        // Önizleme (= pencerede Vazgeç) hiçbir şey yazmaz.
        int history = rt.Db.GetUndoHistory().Count(e => !e.Undone);
        Assert.Equal(p.Fingerprint, rt.PreviewNextUndo()!.Fingerprint);
        Assert.Equal(changed, Bib(rt, "2"));
        Assert.Equal(history, rt.Db.GetUndoHistory().Count(e => !e.Undone));

        // Evet, Geri Al.
        var r = rt.ConfirmUndo(p);
        Assert.True(r.Done, r.Message);
        Assert.Null(r.Changed);
        Assert.Equal(before, Bib(rt, "2"));
    }

    [Fact]
    public async Task Pencere_acikken_kayit_degisirse_geri_alma_yapilmaz_guncel_onizleme_doner()
    {
        await using var s = Create();
        var rt = s.Rt;
        var a = Bib(rt, "3");
        rt.SaveAthlete(a with { Country = "FRA" });
        var shown = rt.PreviewNextUndo()!;
        // Pencere açıkken aynı sporcu yeniden düzenlendi (başka ekrandan).
        rt.SaveAthlete(Bib(rt, "3") with { Club = "Yeni Kulüp" });
        var r = rt.ConfirmUndo(shown);
        Assert.False(r.Done);
        Assert.NotNull(r.Changed);
        Assert.Equal("FRA", Bib(rt, "3").Country);         // hiçbir şey geri alınmadı
        Assert.Equal("Yeni Kulüp", Bib(rt, "3").Club);
        Assert.Contains(r.Changed!.Items, i => i.What == "Kulüp");   // güncel önizleme: artık son işlem (kulüp)
        var again = rt.ConfirmUndo(r.Changed);
        Assert.True(again.Done, again.Message);
        Assert.Equal("", Bib(rt, "3").Club);
        Assert.Equal("FRA", Bib(rt, "3").Country);         // yalnızca onaylanan işlem geri alındı
    }

    [Fact]
    public async Task Toplu_islemde_sporcu_sayisi_ve_kayit_sayisi_gosterilir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var list = rt.Engine.Athletes.Where(x => x.Bib != "1").Select(x => x with { StatusOverride = AthleteStatus.Dns }).ToList();
        Assert.Equal(3, rt.SaveAthletesBulk(list, "Durum DNS"));
        var p = rt.PreviewNextUndo()!;
        Assert.Equal(3, p.Athletes);
        Assert.Equal(3, p.Records);
        Assert.Equal(3, p.Items.Count(i => i.What == "Durum"));
        Assert.Contains("3 sporcu", p.CountText());
        Assert.True(rt.ConfirmUndo(p).Done);
        Assert.All(rt.Engine.Athletes, x => Assert.Null(x.StatusOverride));
    }

    [Fact]
    public async Task Finish_degisikliginde_otomatik_ara_dereceler_ayrica_bildirilir_ve_ham_okumalar_korunur()
    {
        await using var s = Create();
        var rt = s.Rt;
        long raw = RawCount(rt);
        var res = rt.SaveManualDegree(new ManualDegreeRequest("1", null, Gun.AddMinutes(49), new Dictionary<int, DateTime>(), "Fotofiniş", "Reader saati kaydı", true, "Baş hakem"));
        Assert.True(res.Saved, res.Message);
        var p = rt.PreviewNextUndo()!;
        Assert.True(p.OperationId > 0);
        Assert.Equal(1, p.Athletes);
        Assert.Equal(3, p.Degrees);
        Assert.Equal(2, p.Recalculated);                   // CP1, CP2 otomatik yeniden hesaplandı
        Assert.Contains("otomatik", p.CountText());
        var finish = p.Items.Single(i => !i.Recalculated);
        Assert.Equal("00:49:00", finish.Current);
        Assert.StartsWith("00:51:00", finish.Previous);    // geri gelecek gerçek ölçüm (resmi starttan derece)
        Assert.All(p.Items.Where(i => i.Recalculated), i => Assert.Contains("otomatik", i.What));
        Assert.All(p.Items, i => Assert.Equal(("1", "Ad1 Soyad1"), (i.Bib, i.Name)));

        var r = rt.ConfirmUndo(p);
        Assert.True(r.Done, r.Message);
        Assert.Equal(TimeSpan.FromMinutes(51), rt.Engine.GetResult(Bib(rt, "1").Id)!.GunTime);
        Assert.Equal(raw, RawCount(rt));                   // ham chip okumaları aynı
        Assert.Null(rt.PreviewNextUndo());
        var none = rt.ConfirmUndo(p);                      // ikinci onay: işlem kalmadı, hiçbir şey yazılmaz
        Assert.False(none.Done);
    }

    [Fact]
    public async Task Pencere_acikken_yeni_gercek_okuma_gelirse_dogrudan_islem_onayi_yeniden_istenir()
    {
        await using var s = Create();
        var rt = s.Rt;
        var sheet = rt.GetManualSheet("2", out _)!;
        var cp1 = sheet.Rows.Single(r => r.Point.Name == "CP1");
        var save = rt.SaveManualPasses(new ManualSaveRequest("2", [new ManualInput(cp1.Point.Id, ManualInputMode.GunDegree, "00:14:00", cp1.Index)], "Kamera", "Eksik okuma", true));
        Assert.True(save.Saved, save.Message);
        var shown = rt.PreviewPassUndo(save.OperationId);
        Assert.Equal(0, shown.UndoId);
        var item = shown.Items.Single();
        Assert.Equal(("2", "00:14:00", "geçiş yok"), (item.Bib, item.Current, item.Previous));
        // Pencere açıkken sporcunun yeni gerçek okuması geldi.
        rt.Db.AppendReads([Raw(s.Reader["CP2"], Chip(2), Gun.AddMinutes(29))]);
        rt.Rebuild();
        var r = rt.ConfirmUndo(shown);
        Assert.False(r.Done);
        Assert.NotNull(r.Changed);
        Assert.False(rt.Db.GetAssistantOperations().Single(o => o.Id == save.OperationId).Undone);
        Assert.True(rt.ConfirmUndo(r.Changed!).Done);
        Assert.True(rt.Db.GetAssistantOperations().Single(o => o.Id == save.OperationId).Undone);
        // Zaten geri alınmış işlem: engel, hiçbir şey yazılmaz.
        var undone = rt.PreviewPassUndo(save.OperationId);
        Assert.False(undone.CanUndo);
        Assert.False(rt.ConfirmUndo(undone).Done);
    }
}
