using System.Diagnostics;
using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 05: koşu listesi Tag List göğüs numaralarından ("Kayıtsız" satırlar) oluşturulur; başlangıç listesi (Excel)
/// göğüs numarasıyla bu satırları günceller; Tag List'te olmayan sporcu eklenmez; chip bağlantısı ve ham geçişler korunur.
/// </summary>
public class Revizyon05Tests
{
    private static readonly DateTime Gun = new(2026, 12, 6, 9, 0, 0);
    private long _seq;

    private sealed class Setup : IAsyncDisposable
    {
        public required TempDir Dir;
        public required EventRuntime Rt;
        public required string Path;
        public required int StartReader;
        public required int FinishReader;

        public async ValueTask DisposeAsync()
        {
            await Rt.DisposeAsync();
            Dir.Dispose();
        }
    }

    private static Setup Create()
    {
        var dir = new TempDir();
        string path = dir.File("r05.tcc");
        var rt = TestEvents.CreateNew(path, "Revizyon 05 Koşusu", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions());
        var race = rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        rt.SaveRace(new Race(0, "5K", 2, 5000, 1, null, 0));
        var points = rt.Engine.Points;
        var s = rt.SaveReader(new ReaderConfig(0, "Start", "127.0.0.1", 10000, points.Single(p => p.Kind == PointKind.Start).Id, true));
        var f = rt.SaveReader(new ReaderConfig(0, "Finish", "127.0.0.1", 10001, points.Single(p => p.Kind == PointKind.Finish).Id, true));
        rt.SetGun(race.Id, Gun, "test");
        return new Setup { Dir = dir, Rt = rt, Path = path, StartReader = s.Config.Id, FinishReader = f.Config.Id };
    }

    private void Read(Setup s, int readerId, string chip, double secondsAfterGun)
    {
        var p = IpicoLineParser.Parse(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddSeconds(secondsAfterGun)));
        s.Rt.Db.AppendReads([new RawRead(readerId, Guid.NewGuid(), p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, ++_seq)]);
    }

    private static TagListApprovalResult Approve(Setup s, string text, string name = "taglist.csv")
    {
        string path = s.Dir.File(name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var (file, _) = s.Rt.AttachTagList(path);
        return s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null));
    }

    private static string Chip(int n) => "0580" + n.ToString("D8");

    private static List<SheetAthlete> Sheet(string csv)
    {
        var data = TabularReader.Read(Encoding.UTF8.GetBytes(csv));
        return AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells)).Rows.ToList();
    }

    [Fact]
    public async Task Tag_List_her_gogus_numarasi_icin_bir_Kayitsiz_satir_olusturur_kucukten_buyuge()
    {
        await using var s = Create();
        // Sıra karışık, boşluklu numaralar (eksik numaralar üretilmemeli).
        var r = Approve(s, $"Chip;Bib\n{Chip(10)};10\n{Chip(2)};2\n{Chip(100)};100\n{Chip(7)};007\n{Chip(1)};1\n");
        Assert.Equal(5, r.Created);
        Assert.Equal(5, r.Linked);
        var athletes = s.Rt.Engine.Athletes;
        Assert.Equal(5, athletes.Count);
        Assert.Equal(["1", "2", "007", "10", "100"], athletes.OrderBy(a => a.Id).Select(a => a.Bib)); // küçükten büyüğe, baştaki sıfır korunur
        Assert.All(athletes, a =>
        {
            Assert.True(a.IsUnregistered);
            Assert.Equal("Kayıtsız", a.DisplayName);
            Assert.Equal(("", "", "", "", ""), (a.FirstName, a.LastName, a.Country, a.Club, a.AgeCategory)); // isim/bilgi uydurulmaz
            Assert.Equal(AthleteStatus.Registered, s.Rt.Engine.GetResult(a.Id)!.Status);
        });
        Assert.Null(s.Rt.Engine.FindByBib("3")); // eksik numara kendiliğinden oluşturulmadı
        Assert.Equal(Chip(7), s.Rt.Engine.FindByBib("007")!.ChipId); // chip arka planda saklandı
        Assert.Equal(5, s.Rt.Db.GetTagListEntries().Count);
    }

    [Fact]
    public async Task Cakisan_ya_da_bos_gogus_numarasi_onayi_engeller_satir_olusmaz()
    {
        // Revizyon 08: çakışma otomatik çözülmez; onay verilmez, kullanıcı dosyayı düzeltip yeniden yükler.
        await using var s = Create();
        var ex = Assert.Throws<InvalidOperationException>(() => Approve(s, $"Chip;Bib\n{Chip(1)};1\n{Chip(2)};1\n{Chip(3)};3\n{Chip(5)};5\n{Chip(6)};\n"));
        Assert.Contains("çakışan göğüs numarası", ex.Message);
        Assert.Contains("hatalı ya da boş göğüs numarası", ex.Message);
        Assert.Empty(s.Rt.Engine.Athletes);
        Assert.False(s.Rt.HasApprovedTagList);
    }

    [Theory]
    [InlineData("Num;Tag\n1;{1}\n2;{2}\n1;{1}\n")]                 // aynı satır iki kez
    [InlineData("Num;Tag\n1;{1}\n2;{2}\n3;{1}\n")]                 // aynı chip farklı numarayla
    [InlineData("Num;Tag\n1;{1}\n\n\n2;{2}\n\n1;{1}\n\n")]         // aralarda boş satırlar
    public async Task Tekrar_okunan_chip_bulunan_Tag_List_hicbir_kosulda_onaylanamaz(string template)
    {
        await using var s = Create();
        string text = template.Replace("{1}", Chip(1)).Replace("{2}", Chip(2));
        string path = s.Dir.File("tagmap.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var (file, _) = s.Rt.AttachTagList(path);
        // Ekrandaki gibi otomatik tanınan eşleştirmeyle ve her olası sütun/başlık eşleştirmesiyle denenir.
        var (data, det) = s.Rt.ReadTagMap(file.Id);
        Assert.NotNull(det.Mapping);
        Assert.False(TagListAnalyzer.Analyze(data, det.Mapping!).CanApprove);
        var mappings = new List<TagListMapping> { det.Mapping! };
        foreach (bool header in new[] { true, false })
        foreach (char? d in new char?[] { null, ';' })
            mappings.Add(new TagListMapping(header, 1, 0, d));
        foreach (var m in mappings) Assert.Throws<InvalidOperationException>(() => s.Rt.ApproveTagList(file.Id, m));
        Assert.Empty(s.Rt.Engine.Athletes);
        Assert.False(s.Rt.HasApprovedTagList);
        Assert.Equal(text, File.ReadAllText(path)); // tekrarlanan kayıtlar silinmedi
    }

    [Fact]
    public async Task Goğüs_no_sutunu_olmadan_kosu_listesi_olusturulmaz()
    {
        await using var s = Create();
        string path = s.Dir.File("tl.csv");
        File.WriteAllText(path, $"Chip\n{Chip(1)}\n");
        var (file, _) = s.Rt.AttachTagList(path);
        Assert.Throws<InvalidOperationException>(() => s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, -1, null)));
        Assert.Empty(s.Rt.Engine.Athletes);
    }

    [Fact]
    public async Task Baslangic_listesi_Kayitsiz_satirlari_gunceller_cogaltmaz_ve_rapor_verir()
    {
        await using var s = Create();
        Approve(s, $"Chip;Bib\n{Chip(1)};1\n{Chip(2)};2\n{Chip(3)};3\n{Chip(4)};4\n{Chip(5)};5\n");
        int ids = s.Rt.Engine.Athletes.Count;

        var rows = Sheet("Bib;Ad;Soyad;Cinsiyet;Kategori;Mesafe;Ülke;Kulüp\n" +
                         "1;Ayşe;Yılmaz;K;K30-34;10K;TUR;Kulüp A\n" +
                         "2;Ali;Kaya;E;E40-44;5K;TUR;\n" +
                         "5;Can;Öz;E;E20-24;10K;TUR;\n" +
                         "9;Ece;Su;K;K20-24;5K;TUR;\n" +   // Tag List'te yok
                         "2;Tekrar;Kişi;E;;10K;TUR;\n");  // tekrarlanan göğüs no
        var plan = s.Rt.PlanAthleteMatch(rows);
        Assert.True(plan.RestrictedToTagList);
        Assert.Equal(5, plan.RunListCount);              // toplam Tag List kaydı
        Assert.Equal(5, plan.TotalAthletes);              // içe aktarılan sporcu
        Assert.Equal(2, plan.MatchedToRunList);           // 1 ve 5 (2 tekrarlandığı için uygulanmaz)
        Assert.Equal(["9"], plan.NotInTagList.Select(i => i.Row.Bib));
        Assert.Equal(2, plan.DuplicateBibs.Count);
        Assert.Equal(["2", "3", "4"], plan.UnregisteredRemaining.Select(a => a.Bib));

        var (added, updated, _) = s.Rt.ApplyAthleteMatch(plan);
        Assert.Equal((0, 2), (added, updated));
        Assert.Equal(ids, s.Rt.Engine.Athletes.Count); // yeni satır açılmadı
        var ayse = s.Rt.Engine.FindByBib("1")!;
        Assert.Equal(("Ayşe Yılmaz", "K", "K30-34", "TUR", "Kulüp A", Chip(1)), (ayse.DisplayName, ayse.Gender, ayse.AgeCategory, ayse.Country, ayse.Club, ayse.ChipId));
        Assert.Equal("10K", s.Rt.Engine.Races.Single(r => r.Id == ayse.RaceId).Name);
        Assert.Equal(Chip(5), s.Rt.Engine.FindByBib("5")!.ChipId); // Tag List'teki chip korundu
        Assert.Equal("Kayıtsız", s.Rt.Engine.FindByBib("2")!.DisplayName); // eşleşmeyen numara Kayıtsız kalır
        Assert.Null(s.Rt.Engine.FindByBib("9"));

        // Aynı başlangıç listesi tekrar: mükerrer kayıt yok.
        var again = s.Rt.PlanAthleteMatch(rows);
        s.Rt.ApplyAthleteMatch(again);
        Assert.Equal(ids, s.Rt.Engine.Athletes.Count);
        Assert.Single(s.Rt.Engine.Athletes, a => a.FullName == "Ayşe Yılmaz");
    }

    [Fact]
    public async Task Onceki_gecisler_sonradan_iceri_alinan_sporcuya_baglanir_ve_ham_kayit_korunur()
    {
        await using var s = Create();
        Approve(s, $"Chip;Bib\n{Chip(1)};1\n{Chip(2)};2\n");
        Read(s, s.StartReader, Chip(1), 12);
        Read(s, s.FinishReader, Chip(1), 2412);
        s.Rt.Rebuild();

        // Kayıtsız chip geçti: göğüs no ve "Kayıtsız" gösterilir.
        var tracker = new LivePassTracker(s.Rt.Engine);
        var before = tracker.Initialize(100);
        Assert.Contains(before, p => p.Bib == "1" && p.Name == "Kayıtsız");
        Assert.All(before, p => Assert.Equal("", p.RaceName)); // mesafe başlangıçta boş

        var raw = s.Rt.Db.RawCount;
        s.Rt.ApplyAthleteMatch(s.Rt.PlanAthleteMatch(Sheet("Bib;Ad;Soyad;Mesafe\n1;Deniz;Ak;10K\n")));
        TestEvents.AddStartToCourses(s.Rt); // kullanıcı yeni mesafeye "Start Ekle" yaptı
        s.Rt.Engine.Recalculate();
        var a = s.Rt.Engine.FindByChip(Chip(1))!;
        Assert.Equal(("1", "Deniz Ak"), (a.Bib, a.FullName));
        var res = s.Rt.Engine.GetResult(a.Id)!;
        Assert.Equal(AthleteStatus.Finished, res.Status);
        Assert.Equal(TimeSpan.FromSeconds(2400), res.MatTime);
        Assert.Equal(raw, s.Rt.Db.RawCount); // ham okumalar silinmedi/değişmedi

        var after = new LivePassTracker(s.Rt.Engine).Initialize(100);
        Assert.Contains(after, p => p.Bib == "1" && p.Name == "Deniz Ak" && p.RaceName == "10K");
    }

    [Fact]
    public async Task Program_yeniden_acildiginda_sporcu_bilgileri_ve_chip_baglantisi_korunur()
    {
        var dir = new TempDir();
        try
        {
            string path = dir.File("r05.tcc");
            var log = new AppLog(dir.File("log"));
            await using (var rt = TestEvents.CreateNew(path, "Kalıcılık", DataClass.Real, log, new RuntimeOptions()))
            {
                rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
                string tl = dir.File("tl.csv");
                File.WriteAllText(tl, $"Chip;Bib\n{Chip(1)};1\n{Chip(2)};2\n");
                var (file, _) = rt.AttachTagList(tl);
                rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null));
                rt.ApplyAthleteMatch(rt.PlanAthleteMatch(Sheet("Bib;Ad;Soyad;Kulüp\n2;Mert;Can;Kulüp B\n")));
            }
            await using var again = EventRuntime.Open(path, log, new RuntimeOptions());
            Assert.Equal(2, again.Engine.Athletes.Count);
            var mert = again.Engine.FindByBib("2")!;
            Assert.Equal(("Mert Can", "Kulüp B", Chip(2)), (mert.FullName, mert.Club, mert.ChipId));
            Assert.Equal("Kayıtsız", again.Engine.FindByBib("1")!.DisplayName);
            Assert.True(again.HasApprovedTagList);
        }
        finally
        {
            dir.Dispose();
        }
    }

    [Fact]
    public async Task Tag_List_yoksa_onceki_davranis_korunur_ve_yeni_kayit_eklenir()
    {
        await using var s = Create();
        var plan = s.Rt.PlanAthleteMatch(Sheet("Bib;Ad;Soyad\n1;A;B\n"));
        Assert.False(plan.RestrictedToTagList);
        var (added, _, _) = s.Rt.ApplyAthleteMatch(plan);
        Assert.Equal(1, added);
    }

    [Theory]
    [InlineData(25_000)]
    [InlineData(100_000)]
    public async Task Buyuk_Tag_List_ve_baslangic_listesi(int n)
    {
        await using var s = Create();
        var tl = new StringBuilder("Chip;Bib\n");
        for (int i = n; i >= 1; i--) tl.Append(Chip(i)).Append(';').Append(i).Append('\n'); // ters sırada
        var progress = new List<int>();
        string path = s.Dir.File("big.csv");
        File.WriteAllText(path, tl.ToString());
        var (file, _) = s.Rt.AttachTagList(path);
        var sw = Stopwatch.StartNew();
        var r = s.Rt.ApproveTagList(file.Id, new TagListMapping(true, 0, 1, null), new Progress<int>(progress.Add));
        long approveMs = sw.ElapsedMilliseconds;
        Assert.Equal(n, r.Created);
        Assert.Equal(n, s.Rt.Engine.Athletes.Count);
        Assert.Equal("1", s.Rt.Engine.Athletes.MinBy(a => a.Id)!.Bib);
        Assert.Equal(n.ToString(), s.Rt.Engine.Athletes.MaxBy(a => a.Id)!.Bib);
        Assert.All(s.Rt.Engine.Athletes, a => Assert.True(a.IsUnregistered));

        // Başlangıç listesi: yarısı + Tag List'te olmayan 10 sporcu.
        var sheet = new StringBuilder("Bib;Ad;Soyad;Mesafe\n");
        for (int i = 1; i <= n; i += 2) sheet.Append(i).Append(";Ad").Append(i).Append(";Soyad;10K\n");
        for (int i = 1; i <= 10; i++) sheet.Append(n + i).Append(";Yok;Yok;10K\n");
        sw.Restart();
        var plan = s.Rt.PlanAthleteMatch(Sheet(sheet.ToString()));
        s.Rt.ApplyAthleteMatch(plan);
        long importMs = sw.ElapsedMilliseconds;
        Assert.Equal((n + 1) / 2, plan.MatchedToRunList);
        Assert.Equal(10, plan.NotInTagList.Count);
        Assert.Equal(n, s.Rt.Engine.Athletes.Count);
        Assert.Equal(n / 2, s.Rt.Engine.Athletes.Count(a => a.IsUnregistered));
        Assert.All(s.Rt.Engine.Athletes, a => Assert.Equal(Chip(int.Parse(a.Bib)), a.ChipId)); // chip bağlantısı korundu
        Console.WriteLine($"R05 {n}: Tag List onayı {approveMs} ms, başlangıç listesi {importMs} ms");
    }
}
