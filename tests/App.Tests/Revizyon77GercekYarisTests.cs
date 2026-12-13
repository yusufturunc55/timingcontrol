using Timing.App;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 77: GERÇEK yarış klasörünün GEÇİCİ KOPYASINDA e-posta / telefon tamamlaması (kaynak <c>YBT_R35_REAL</c>; <c>derle.ps1</c> C:\YBT
/// yarışlarını yazar). Derece, chip, kategori, mesafe, grup, sıralama ve ham okumalar değişmez; bilgiler yeniden açılışta korunur.
/// İsteğe bağlı <c>YBT_R77_STARTLIST</c> (gerçek StartList .xlsx) ve <c>YBT_R77_BIB</c> (göğüs no sütun başlığı, ör. dosyada öneri yoksa):
/// tamamlanan telefonlar StartList'teki aynı göğüs numarasının telefonuyla karşılaştırılır. Kişi bilgisi çıktıya YAZILMAZ (yalnızca sayılar).
/// Değişken yoksa test HİÇBİR ŞEY DENETLEMEDEN geçer ve bunu yazar. Özgün klasöre yazılmaz.
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon77GercekYarisTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Folders() => Revizyon35GercekYarisTests.Folders();

    private sealed record Snap(Athlete A, AthleteStatus? Status, TimeSpan? Gun, TimeSpan? Mat, int? Rank, int? CatRank);

    private static Dictionary<int, Snap> Take(EventRuntime rt)
    {
        rt.RecalculateNow();
        return rt.Engine.Athletes.ToDictionary(a => a.Id, a =>
        {
            var r = rt.Engine.GetResult(a.Id);
            return new Snap(a, r?.Status, r?.GunTime, r?.MatTime, r?.OverallRank, r?.CategoryRank);
        });
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public async Task Gercek_yaris_kopyasinda_eposta_telefon_tamamlanir_derece_ve_siralama_degismez(string real)
    {
        if (real.Length == 0)
        {
            output.WriteLine("YBT_R35_REAL tanımlı değil ya da YBT.db yok: gerçek yarış kopyası DENETLENMEDİ.");
            return;
        }
        using var dir = new TempDir();
        string copy = dir.File("Kopya");
        RaceFolder.CopyTree(real, copy);
        string db = Path.Combine(copy, RaceFolder.DbFileName);
        var opts = new RuntimeOptions { FolderServices = false };

        // 1) Tamamlama öncesi durum (diğer açılış düzeltmeleri bu açılışta yapılır; tamamlama kapalı).
        using (var d = EventDatabase.Open(db)) d.SetSetting(EventRuntime.ContactsR77Key, "1");
        Dictionary<int, Snap> before;
        long raw;
        await using (var rt0 = EventRuntime.Open(db, new AppLog(dir.File("log0")), opts))
        {
            before = Take(rt0);
            raw = rt0.Db.RawCount;
        }
        using (var d = EventDatabase.Open(db)) d.SetSetting(EventRuntime.ContactsR77Key, "0");

        // 2) Tamamlama (Revizyon 77 açılışı).
        Dictionary<int, Snap> after;
        await using (var rt = EventRuntime.Open(db, new AppLog(dir.File("log1")), opts))
        {
            output.WriteLine($"=== {Path.GetFileName(real)}: {before.Count} sporcu, eski program: {rt.IsLegacyRace} ===");
            foreach (var r in rt.LastContactBackfill)
            {
                output.WriteLine(r.Problem is { } p ? $"{r.Source}: OKUNAMADI — {p}" : $"{r.Source}: {r.Result!.Summary()}");
            }
            after = Take(rt);
            Assert.Equal(raw, rt.Db.RawCount);
        }
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        int emailBefore = before.Values.Count(s => s.A.Email.Length > 0), phoneBefore = before.Values.Count(s => s.A.Phone.Length > 0);
        int emailAfter = after.Values.Count(s => s.A.Email.Length > 0), phoneAfter = after.Values.Count(s => s.A.Phone.Length > 0);
        output.WriteLine($"E-postası olan sporcu: {emailBefore} → {emailAfter}; telefonu olan sporcu: {phoneBefore} → {phoneAfter}");
        foreach (var (id, b) in before)
        {
            var a = after[id];
            Assert.Equal(b.A with { Email = a.A.Email, Phone = a.A.Phone }, a.A); // yalnızca iletişim alanları
            if (b.A.Email.Length > 0) Assert.Equal(b.A.Email, a.A.Email);           // dolu alan korunur
            if (b.A.Phone.Length > 0) Assert.Equal(b.A.Phone, a.A.Phone);
            Assert.True(a.A.Phone.Length == 0 || ContactBackfill.IsPhone(a.A.Phone));
            Assert.True(a.A.Email.Length == 0 || ContactBackfill.IsEmail(a.A.Email));
            Assert.Equal((b.Status, b.Gun, b.Mat, b.Rank, b.CatRank), (a.Status, a.Gun, a.Mat, a.Rank, a.CatRank));
        }

        // 3) Program kapatılıp açıldığında bilgiler korunur; tamamlama yeniden çalışmaz.
        await using (var rt2 = EventRuntime.Open(db, new AppLog(dir.File("log2")), opts))
        {
            Assert.Empty(rt2.LastContactBackfill);
            foreach (var a in rt2.Engine.Athletes)
            {
                Assert.Equal(after[a.Id].A.Email, a.Email);
                Assert.Equal(after[a.Id].A.Phone, a.Phone);
            }
        }

        // 4) İsteğe bağlı: gerçek StartList ile karşılaştırma (göğüs no + telefon; yalnızca sayılar yazılır).
        if (Environment.GetEnvironmentVariable("YBT_R77_STARTLIST") is not { Length: > 0 } list || !File.Exists(list))
        {
            output.WriteLine("YBT_R77_STARTLIST tanımlı değil: StartList karşılaştırması YAPILMADI.");
            return;
        }
        var data = TabularReader.Read(await File.ReadAllBytesAsync(list));
        var header = data.FirstNonBlank!.Cells;
        var cols = AthleteSheet.SuggestColumns(header);
        if (!cols.ContainsKey(AthleteField.Bib) && Environment.GetEnvironmentVariable("YBT_R77_BIB") is { Length: > 0 } bibHeader)
        {
            int i = header.ToList().FindIndex(h => string.Equals(h.Trim(), bibHeader, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) cols[AthleteField.Bib] = i;
        }
        Assert.True(cols.ContainsKey(AthleteField.Bib), "StartList'te göğüs no sütunu bulunamadı (YBT_R77_BIB ile verin).");
        var sheet = AthleteSheet.Parse(data, true, cols).Rows;
        var byBib = sheet.Where(r => r.Bib.Length > 0).GroupBy(r => r.Bib, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single(), StringComparer.OrdinalIgnoreCase);
        int listPhone = sheet.Count(r => (r.Phone ?? "").Trim().Length > 0), listEmail = sheet.Count(r => (r.Email ?? "").Trim().Length > 0);
        int same = 0, differ = 0, filledNotInList = 0, listPhoneMissingInRace = 0, differOtherPerson = 0, differSameDigits = 0, differLegacyDigitsInList = 0;
        static string Digits(string t) => new([.. t.Where(char.IsAsciiDigit)]);
        foreach (var s in after.Values)
        {
            byBib.TryGetValue(s.A.Bib, out var row);
            string lp = (row?.Phone ?? "").Trim();
            if (s.A.Phone.Length > 0)
            {
                if (lp.Length == 0) filledNotInList++;
                else if (lp == s.A.Phone) same++;
                else
                {
                    differ++;
                    // Fark nedeni (yalnızca sayılır): StartList'te bu göğüs no başka kişide mi, rakamlar aynı mı (yazım biçimi)?
                    var src = new ContactSourceRow(row!.LineNo, row.Bib, row.FirstName, row.LastName, null, lp);
                    if (ContactBackfill.SamePerson(s.A, src) != true) differOtherPerson++;
                    else if (Digits(lp) == Digits(s.A.Phone)) differSameDigits++;
                    else if (Digits(lp).EndsWith(Digits(s.A.Phone), StringComparison.Ordinal) || Digits(s.A.Phone).EndsWith(Digits(lp), StringComparison.Ordinal)) differLegacyDigitsInList++;
                }
            }
            else if (lp.Length > 0) listPhoneMissingInRace++;
        }
        output.WriteLine($"StartList: {sheet.Count} satır, telefonlu {listPhone}, e-postalı {listEmail} (e-posta sütunu: {(cols.ContainsKey(AthleteField.Email) ? "var" : "YOK")})");
        output.WriteLine($"Karşılaştırma: telefon StartList ile aynı {same}, farklı {differ}, StartList'te telefonu olmayan ama yarışta dolu {filledNotInList}, StartList'te var ama yarışta boş {listPhoneMissingInRace}");
        output.WriteLine($"Farklı telefonların nedeni: StartList'te aynı göğüs no başka kişide {differOtherPerson}, rakamlar aynı (yazım farkı) {differSameDigits}, " +
            $"biri ötekinin sonu (ülke kodu / baştaki 0) {differLegacyDigitsInList}, diğer {differ - differOtherPerson - differSameDigits - differLegacyDigitsInList}");
    }
}
