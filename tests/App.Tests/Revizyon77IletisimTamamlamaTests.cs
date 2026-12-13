using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 77: StartList e-posta / telefon aktarımı ve mevcut yarışlarda tamamlama. SENTETİK veri (gerçek kişi bilgisi yok).
/// Kök neden: eski program yarışı dönüştürülürken sporcu dosyasının Email / Phone alanları okunmuyordu.
/// </summary>
public class Revizyon77IletisimTamamlamaTests
{
    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static (TempDir Dir, string Path, EventRuntime Rt) Create(int athletes = 5)
    {
        var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        var rt = TestEvents.CreateNew(path, "Revizyon 77 Test", DataClass.Real, new AppLog(dir.File("log")), Quiet);
        rt.SaveRace(new Race(0, "10K", 1, 10000, 1, null, 0));
        rt.ImportAthletes([.. Enumerable.Range(1, athletes).Select(i => new ImportedAthlete(i.ToString(), "", "Ayşe" + i, "Yılmaz", "10K", "TUR", "", "K", "30-34"))]);
        return (dir, path, rt);
    }

    private static Athlete Bib(EventRuntime rt, string bib) => rt.Engine.Athletes.Single(a => a.Bib == bib);

    [Theory]
    [InlineData("Email")]
    [InlineData("E-mail")]
    [InlineData("Mail")]
    [InlineData("E-posta")]
    [InlineData("  E-POSTA  ")]
    [InlineData("e-Posta")]
    [InlineData("E Mail")]
    public void Eposta_sutun_adlari_taninir(string header)
    {
        var cols = AthleteSheet.SuggestColumns(["Bib", "Ad", header]);
        Assert.Equal(2, cols[AthleteField.Email]);
    }

    [Theory]
    [InlineData("Phone")]
    [InlineData("Mobile")]
    [InlineData("GSM")]
    [InlineData("Telephone")]
    [InlineData("Telefon")]
    [InlineData("Cep Telefonu")]
    [InlineData(" CEP TELEFONU ")]
    [InlineData("cep  telefonu")]
    [InlineData("TELEFON")]
    public void Telefon_sutun_adlari_taninir(string header)
    {
        var cols = AthleteSheet.SuggestColumns(["Bib", "Ad", header]);
        Assert.Equal(2, cols[AthleteField.Phone]);
    }

    [Fact]
    public void Gercek_StartList_basliklari_telefon_sutununu_bulur()
    {
        // Gerçek StartList dosyalarının başlık satırı (yalnızca sütun adları; kişi bilgisi yok).
        string[] header = ["Sn", "SnPrefix", "First Name", "Middle Name", "Last Name", "Distance", "Affiliation", "Category", "Phone", "Country", "City", "Town"];
        var cols = AthleteSheet.SuggestColumns(header);
        Assert.Equal(8, cols[AthleteField.Phone]);
        Assert.False(cols.ContainsKey(AthleteField.Email)); // dosyada e-posta sütunu yok — uydurulmaz
    }

    [Theory]
    [InlineData("ad@ornek.com", true)]
    [InlineData("a.b+c@alt.ornek.com.tr", true)]
    [InlineData("Türkiye", false)]
    [InlineData("ad@ornek", false)]
    [InlineData("ad @ornek.com", false)]
    [InlineData("@ornek.com", false)]
    [InlineData("a@b@c.com", false)]
    [InlineData("", false)]
    public void Eposta_bicimi(string value, bool ok) => Assert.Equal(ok, ContactBackfill.IsEmail(value));

    [Theory]
    [InlineData("05321234567", true)]
    [InlineData("+905321234567", true)]
    [InlineData("905321234567", true)]
    [InlineData("+90 (532) 123-45-67", true)]
    [InlineData("123", false)]
    [InlineData("Türkiye", false)]
    [InlineData("0532+1234567", false)]
    [InlineData("", false)]
    public void Telefon_bicimi(string value, bool ok) => Assert.Equal(ok, ContactBackfill.IsPhone(value));

    [Fact]
    public void Eski_sporcu_dosyasi_Email_ve_Phone_alanlarini_okur()
    {
        var list = LegacyFormats.ParseContestants(["'açıklama", "Ali;Can;Demir;101;0;TUR;M30-34;10K;ali@ornek.com;+905321112233;Gender#Male^City#X;Normal"], []);
        var c = Assert.Single(list);
        Assert.Equal("ali@ornek.com", c.Email);
        Assert.Equal("+905321112233", c.Phone);
        Assert.Equal("Gender#Male^City#X", c.ExtraInfo);
        Assert.Equal("Normal", c.State);
        var row = Assert.Single(ContactBackfill.FromLegacy(list));
        Assert.Equal("Ali Can", row.FirstName); // ikinci ad yarışa aktarılırken olduğu gibi ada eklenir
    }

    [Fact]
    public void Plan_yalnizca_bos_alani_doldurur_ve_kimligi_dogrular()
    {
        Athlete A(int id, string bib, string fn, string ln, string email = "", string phone = "") =>
            new(id, bib, "", fn, ln, 1, "", "", "", "", null, "", 0, email, phone);
        var athletes = new[]
        {
            A(1, "1", "Ayşe", "Yılmaz"),
            A(2, "2", "Mehmet Ali", "Kaya", phone: "05550000000"),          // elle girilmiş telefon korunur
            A(3, "3", "Can", "Demir"),
            A(4, "4", "", ""),                                               // adsız kayıt: doğrulanamaz
            A(5, "5", "Zeynep", "Şahin"),
        };
        var rows = new[]
        {
            new ContactSourceRow(2, "1", "AYSE", "YILMAZ", "ayse@ornek.com", "+905321234567"),  // Türkçe / büyük harf farkı aynı kişi
            new ContactSourceRow(3, "2", "Mehmet", "Kaya", "", "905329999999"),                   // ikinci ad ayrı sütunda; telefon korunur
            new ContactSourceRow(4, "3", "Cem", "Demir", "cem@ornek.com", "05320000000"),         // ad uyuşmuyor → yazılmaz
            new ContactSourceRow(5, "4", "X", "Y", "", "05321111111"),
            new ContactSourceRow(6, "5", "Zeynep", "Şahin", "Türkiye", "123"),                    // biçimsiz değerler yazılmaz
            new ContactSourceRow(7, "9", "Yok", "Kişi", "", "05322222222"),                       // göğüs no yarışta yok
            new ContactSourceRow(8, "6", "A", "B", "", "05323333333"),
            new ContactSourceRow(9, "6", "C", "D", "", "05324444444"),                            // tekrarlanan göğüs no
        };
        var plan = ContactBackfill.Plan(athletes, rows);
        var change = Assert.Single(plan.Changes);
        Assert.Equal((1, "ayse@ornek.com", "+905321234567"), change);
        Assert.Equal(1, plan.EmailFilled);
        Assert.Equal(1, plan.PhoneFilled);
        Assert.Equal(1, plan.PhoneKept);
        Assert.Equal(1, plan.Skip(ContactSkipReason.NameMismatch));
        Assert.Equal(1, plan.Skip(ContactSkipReason.NoName));
        Assert.Equal(1, plan.Skip(ContactSkipReason.InvalidEmail));
        Assert.Equal(1, plan.Skip(ContactSkipReason.InvalidPhone));
        Assert.Equal(1, plan.Skip(ContactSkipReason.BibNotFound));
        Assert.Equal(2, plan.Skip(ContactSkipReason.DuplicateBib));
        Assert.DoesNotContain("0532", plan.Summary()); // özet kişisel veri içermez
    }

    [Fact]
    public async Task StartList_aktarimi_telefonu_metin_olarak_korur_ve_bos_hucre_doluyu_silmez()
    {
        var (dir, path, rt) = Create(3);
        try
        {
            static (AthleteSheetResult, Dictionary<AthleteField, int>) Sheet(string csv)
            {
                var data = TabularReader.Read(Encoding.UTF8.GetBytes(csv));
                var cols = AthleteSheet.SuggestColumns(data.FirstNonBlank!.Cells);
                return (AthleteSheet.Parse(data, true, cols), cols);
            }
            var (sheet, cols) = Sheet("Bib;Ad;Soyad;Mesafe;E-posta;Cep Telefonu\n1;Ayşe1;Yılmaz;10K;ayse1@ornek.com;+905321234567\n2;Ayşe2;Yılmaz;10K;;05321234567\n3;Ayşe3;Yılmaz;10K;;\n");
            Assert.Equal(4, cols[AthleteField.Email]);
            Assert.Equal(5, cols[AthleteField.Phone]);
            rt.ApplyAthleteMatch(AthleteMatcher.Plan(rt.Engine.Athletes, sheet.Rows));
            Assert.Equal("+905321234567", Bib(rt, "1").Phone);
            Assert.Equal("05321234567", Bib(rt, "2").Phone);
            Assert.Equal("ayse1@ornek.com", Bib(rt, "1").Email);

            // Elle girilen telefon; StartList yeniden yüklenince boş hücre bunu SİLMEZ.
            rt.SaveAthlete(Bib(rt, "3") with { Phone = "05559876543", Email = "elle@ornek.com" });
            rt.ApplyAthleteMatch(AthleteMatcher.Plan(rt.Engine.Athletes, sheet.Rows));
            Assert.Equal("05559876543", Bib(rt, "3").Phone);
            Assert.Equal("elle@ornek.com", Bib(rt, "3").Email);

            await rt.DisposeAsync();
            rt = EventRuntime.Open(path, new AppLog(dir.File("log2")), Quiet);
            Assert.Equal("+905321234567", Bib(rt, "1").Phone);
            Assert.Equal("05321234567", Bib(rt, "2").Phone);
            Assert.Equal("05559876543", Bib(rt, "3").Phone);
        }
        finally
        {
            await rt.DisposeAsync();
            dir.Dispose();
        }
    }

    [Fact]
    public async Task Mevcut_yaris_acilista_eski_sporcu_dosyasindan_bir_kez_tamamlanir_sonuc_degismez()
    {
        var (dir, path, rt) = Create(4);
        try
        {
            rt.SaveAthlete(Bib(rt, "2") with { Phone = "05550001122" }); // elle düzeltilmiş
            var before = rt.Engine.Athletes.ToDictionary(a => a.Id);
            var results = before.Keys.ToDictionary(id => id, id => rt.Engine.GetResult(id));
            rt.Db.SetSetting(EventRuntime.ContactsR77Key, "0"); // Revizyon 77 öncesi yarış gibi
            await rt.DisposeAsync();

            string legacy = Path.Combine(dir.Path, RaceFolder.ImportDir, "Eski program");
            Directory.CreateDirectory(legacy);
            await File.WriteAllLinesAsync(Path.Combine(legacy, RaceFolder.ContestantsFile),
            [
                "'You can use a \"'\" to comment.",
                "Ayşe1;;Yılmaz;1;0;TUR;K30-34;10K;Türkiye;905321234567;Gender#Female;Normal",  // Email alanında ülke adı → e-posta yazılmaz
                "Ayşe2;;Yılmaz;2;0;TUR;K30-34;10K;ayse2@ornek.com;905329999999;;Normal",        // telefon elle girilmiş → korunur; e-posta doldurulur
                "Başka;;Kişi;3;0;TUR;K30-34;10K;;905321111111;;Normal",                          // ad uyuşmuyor → yazılmaz
                "Ayşe4;;Yılmaz;4;0;TUR;K30-34;10K;;;;Normal",
            ]);
            string originalText = await File.ReadAllTextAsync(Path.Combine(legacy, RaceFolder.ContestantsFile));

            rt = EventRuntime.Open(path, new AppLog(dir.File("log2")), Quiet);
            var report = Assert.Single(rt.LastContactBackfill);
            Assert.Null(report.Problem);
            Assert.Equal(1, report.Result!.PhoneFilled);
            Assert.Equal(1, report.Result.EmailFilled);
            Assert.Equal(1, report.Result.PhoneKept);
            Assert.Equal(1, report.Result.Skip(ContactSkipReason.InvalidEmail));
            Assert.Equal(1, report.Result.Skip(ContactSkipReason.NameMismatch));
            Assert.Equal("905321234567", Bib(rt, "1").Phone);
            Assert.Equal("", Bib(rt, "1").Email);
            Assert.Equal("05550001122", Bib(rt, "2").Phone);
            Assert.Equal("ayse2@ornek.com", Bib(rt, "2").Email);
            Assert.Equal("", Bib(rt, "3").Phone);
            // Kaynak dosya değişmez; işlem öncesi yedek alınır.
            Assert.Equal(originalText, await File.ReadAllTextAsync(Path.Combine(legacy, RaceFolder.ContestantsFile)));
            Assert.Contains(Directory.EnumerateFiles(Path.Combine(dir.Path, RaceFolder.BackupDir)), f => Path.GetFileName(f).Contains(BackupManager.SafetyMarker, StringComparison.Ordinal));
            // Derece, chip, kategori, mesafe, grup ve sıralama değişmez.
            foreach (var a in rt.Engine.Athletes)
            {
                var b = before[a.Id];
                Assert.Equal(b with { Email = a.Email, Phone = a.Phone }, a);
                var r0 = results[a.Id];
                var r1 = rt.Engine.GetResult(a.Id);
                Assert.Equal(r0?.Status, r1?.Status);
                Assert.Equal(r0?.GunTime, r1?.GunTime);
                Assert.Equal(r0?.OverallRank, r1?.OverallRank);
            }
            // Kişisel veri günlüğe yazılmaz.
            foreach (string log in Directory.EnumerateFiles(dir.File("log2"), "*", SearchOption.AllDirectories))
            {
                Assert.DoesNotContain("905321234567", await File.ReadAllTextAsync(log));
            }
            Assert.NotEmpty(Directory.EnumerateFiles(dir.File("log2"), "*", SearchOption.AllDirectories));

            // Kalıcı; ikinci açılışta yeniden çalışmaz (sonradan elle silinen alan yeniden doldurulmaz).
            rt.SaveAthlete(Bib(rt, "1") with { Phone = "" });
            await rt.DisposeAsync();
            rt = EventRuntime.Open(path, new AppLog(dir.File("log3")), Quiet);
            Assert.Empty(rt.LastContactBackfill);
            Assert.Equal("", Bib(rt, "1").Phone);
            Assert.Equal("ayse2@ornek.com", Bib(rt, "2").Email);
        }
        finally
        {
            await rt.DisposeAsync();
            dir.Dispose();
        }
    }

    [Fact]
    public async Task Import_klasorundeki_StartList_kopyasindan_tamamlanir_baslik_kesin_degilse_dosya_kullanilmaz()
    {
        var (dir, path, rt) = Create(3);
        try
        {
            rt.Db.SetSetting(EventRuntime.ContactsR77Key, "0");
            await rt.DisposeAsync();
            string import = Path.Combine(dir.Path, RaceFolder.ImportDir);
            Directory.CreateDirectory(import);
            await File.WriteAllTextAsync(Path.Combine(import, "StartList.csv"),
                "Bib;Ad;Soyad;Mesafe;E-mail;GSM\n1;Ayşe1;Yılmaz;10K;a1@ornek.com;05321234567\n2;Ayşe2;Yılmaz;10K;;+905329999999\n", Encoding.UTF8);
            // İki aday telefon sütunu: hangisi olduğu tahmin edilmez → bu dosyadan hiçbir şey yazılmaz.
            await File.WriteAllTextAsync(Path.Combine(import, "Belirsiz.csv"), "Bib;Ad;Soyad;Telefon;Cep Telefonu\n3;Ayşe3;Yılmaz;05320000000;05321111111\n", Encoding.UTF8);
            await File.WriteAllTextAsync(Path.Combine(import, "TagList.csv"), "Bib;Chip\n1;058000000001\n", Encoding.UTF8);

            rt = EventRuntime.Open(path, new AppLog(dir.File("log2")), Quiet);
            Assert.Equal("05321234567", Bib(rt, "1").Phone);
            Assert.Equal("a1@ornek.com", Bib(rt, "1").Email);
            Assert.Equal("+905329999999", Bib(rt, "2").Phone);
            Assert.Equal("", Bib(rt, "3").Phone);
            Assert.Equal(1, rt.LastContactBackfill.Count(r => r.Result is { Changes.Count: > 0 }));
        }
        finally
        {
            await rt.DisposeAsync();
            dir.Dispose();
        }
    }

    [Fact]
    public async Task Yeni_yarista_acilis_tamamlamasi_calismaz()
    {
        var (dir, path, rt) = Create(1);
        try
        {
            Assert.Equal("1", rt.Db.GetSetting(EventRuntime.ContactsR77Key));
            string import = Path.Combine(dir.Path, RaceFolder.ImportDir);
            Directory.CreateDirectory(import);
            await File.WriteAllTextAsync(Path.Combine(import, "StartList.csv"), "Bib;Ad;Soyad;Telefon\n1;Ayşe1;Yılmaz;05321234567\n", Encoding.UTF8);
            await rt.DisposeAsync();
            rt = EventRuntime.Open(path, new AppLog(dir.File("log2")), Quiet);
            Assert.Empty(rt.LastContactBackfill);
            Assert.Equal("", Bib(rt, "1").Phone);
        }
        finally
        {
            await rt.DisposeAsync();
            dir.Dispose();
        }
    }
}
