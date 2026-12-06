using Timing.App;
using Timing.App.Assistant;
using Timing.App.Processing;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 29: kalıcı veri işleme motoru — SENTETİK veriyle (gerçek ad / göğüs no / chip yok) kalıcı regresyon testleri. Her test gerçek
/// yarışlarda bulunan bir kök nedeni temsil eder:
/// <list type="bullet">
/// <item>Tag List'te tek çakışma bütün chiplerin bağlanmasını engelliyordu (maraton: 0 chip → 0 derece).</item>
/// <item>Başlıksız TagMap ("1,0580…") reddediliyordu (Avrupa Etabı).</item>
/// <item>"ham:Finish;A:B:C" iki nokta ayırıcısı ve mesafe listesi okunmuyordu.</item>
/// <item>Adsız yerel reader kayıtları ("Reader 10.0.0.5 1.txt") hiçbir noktaya atanmıyordu; ara nokta reader'ı ortak halı sanılmamalı.</item>
/// <item>Önceki sürümün oluşturduğu YBT.db açılınca yeni kurallar uygulanmıyordu; kesinleştirilmiş sonuçta onay gerekir.</item>
/// </list>
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon29IslemeMotoruTests(ITestOutputHelper output)
{
    private static readonly DateTime Day = new(2026, 4, 12);
    private static readonly DateTime G10 = Day.Add(new TimeSpan(9, 0, 0));
    private static readonly DateTime G5 = Day.Add(new TimeSpan(9, 30, 0));
    private const string A = "058000001a01", B = "058000001b02", C = "058000001c03", D = "058000001d04", X = "058000001e05";

    private static RuntimeOptions Quiet => new() { FolderServices = false };

    private static string R(byte reader, string chip, DateTime t, byte counter = 1) => IpicoLineBuilder.BuildTagLine(reader, chip, 0, counter, t);

    /// <summary>
    /// Eski program klasörü: 10K (Start#CP1#Finish) ve 5K (Start#CP1#Finish); sporcular 1, 2, 4 (10K) ve 3 (5K).
    /// <paramref name="tagMap"/>: TagMap içeriği (null = TagMap yok).
    /// </summary>
    private static void WriteFolder(string folder, string[]? tagMap, bool namedFiles = true)
    {
        string rd = Path.Combine(folder, "ReaderData");
        Directory.CreateDirectory(rd);
        File.WriteAllLines(Path.Combine(folder, "EventData.txt"),
        [
            "'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints",
            $"10K;1;0,0,0;True;1;Cumulative;{G10.Ticks};Start#CP1#Finish",
            $"5K;1;0,0,0;True;1;Cumulative;{G5.Ticks};Start#CP1#Finish",
        ]);
        File.WriteAllLines(Path.Combine(folder, "Contestants.txt"),
        [
            "'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State",
            "Ada;;Bir;1;0;TUR;M;10K;;;Gender#Male;Normal",
            "Ece;;İki;2;0;TUR;F;10K;;;Gender#Female;Normal",
            "Can;;Üç;3;0;TUR;M;5K;;;Gender#Male;Normal",
            "Deniz;;Dört;4;0;TUR;F;10K;;;Gender#Female;Normal",
        ]);
        if (tagMap is not null) File.WriteAllLines(Path.Combine(folder, "TagMap.txt"), tagMap);
        if (namedFiles)
        {
            File.WriteAllLines(Path.Combine(rd, "Start-FSLS.txt"), [R(1, A, G10.AddSeconds(20)) + ";Start", R(1, B, G10.AddSeconds(25)) + ";Start", R(1, C, G5.AddSeconds(15)) + ";Start"]);
            File.WriteAllLines(Path.Combine(rd, "CP1-FSLS.txt"), [R(1, A, G10.AddMinutes(20)) + ";CP1", R(1, B, G10.AddMinutes(22)) + ";CP1", R(1, C, G5.AddMinutes(12)) + ";CP1"]);
            // Mesafe listesi alanı (eski programın Finish istasyonu birden fazla mesafeye ait)
            File.WriteAllLines(Path.Combine(rd, "Finish-FSLS.txt"), [R(2, A, G10.AddMinutes(45)) + ";Finish;10K:5K", R(2, C, G5.AddMinutes(28)) + ";Finish;10K:5K"]);
            // İki nokta ayırıcısı: "ham:Finish;10K:5K" (gerçek dosyada görüldü)
            File.WriteAllLines(Path.Combine(rd, "Finish-2-FSLS.txt"), [R(2, B, G10.AddMinutes(50)) + ":Finish;10K:5K"]);
        }
        foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
    }

    private static (int Gun, int Mat, int Chips) Results(EventRuntime rt)
    {
        var res = rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)).OfType<AthleteResult>().ToList();
        return (res.Count(r => r.GunTime is not null), res.Count(r => r.MatTime is not null), rt.Engine.Athletes.Count(a => !a.IsUnregistered && a.ChipId.Length > 0));
    }

    [Fact]
    public void Baslıksiz_TagMap_yalniz_eski_yarista_icerikle_taninir()
    {
        byte[] content = System.Text.Encoding.UTF8.GetBytes($"1,{A}\n2,{B}\n3,{C}\n");
        var (_, interactive) = TagListFormatDetector.Read(content);
        Assert.Null(interactive.Mapping);                                     // Tag List ekranı: başlık yoksa tahmin yok (Revizyon 08)
        var (data, legacy) = TagListFormatDetector.ReadLegacy(content);
        Assert.NotNull(legacy.Mapping);
        Assert.Equal((false, 1, 0), (legacy.Mapping!.HasHeader, legacy.Mapping.ChipColumn, legacy.Mapping.BibColumn));
        Assert.Equal(3, TagListAnalyzer.Analyze(data, legacy.Mapping).BibRows.Count(r => r.ChipId.Length > 0));
        // İki sütunlu ama chip / göğüs no yapısında olmayan dosya tanınmaz
        Assert.Null(TagListFormatDetector.ReadLegacy(System.Text.Encoding.UTF8.GetBytes("a,b\nc,d\n")).Detection.Mapping);
    }

    [Fact]
    public async Task Celiskili_TagMap_kismi_baglanir_mesafe_listesi_ve_iki_nokta_ayirici_okunur()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        // Çakışma: 4 ve 5 numara aynı chip (D). Diğerleri bağlanmalı; 4'e chip tahminle bağlanmamalı.
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}", $"5,{D}"]);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        Assert.Equal(3, report.Chips);
        Assert.True(report.Scan!.Consistent);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        var (gun, mat, chips) = Results(rt);
        Assert.Equal(3, chips);
        Assert.Equal(3, gun);                                                  // A, C (mesafe listesi) ve B (iki nokta ayırıcı)
        Assert.Equal(3, mat);
        Assert.Equal("", rt.Engine.Athletes.Single(a => a.Bib == "4").ChipId); // çakışan satır bağlanmadı
        Assert.Equal(0, rt.Db.CountUnassigned());
        var integrity = RaceIntegrity.Run(rt);
        output.WriteLine(integrity.ToText());
        Assert.Contains(integrity.Findings, f => f.Stage == 4 && f.Title.StartsWith("Tag List kısmi", StringComparison.Ordinal));
        Assert.DoesNotContain(integrity.Findings, f => f.Title.StartsWith("KRİTİK", StringComparison.Ordinal));
        Assert.Equal(EventRuntime.ProcessingVersion, rt.StoredProcessingVersion);
    }

    [Fact]
    public async Task Onceki_surum_veritabani_acilinca_yedek_alinip_yeniden_islenir_ham_kayit_korunur()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, tagMap: null);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        long raw;
        // Önceki sürümün bıraktığı durum: TagMap yarışa kaydedildi ama onaylanmadı (chip yok), mesafe listeli okuma "mesafe yok" diye atanamayan
        // kaldı, işleme motoru sürümü yok.
        string tagMap = dir.File("TagMap.txt");
        File.WriteAllLines(tagMap, [$"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        string extra = R(3, D, G10.AddMinutes(55));
        await using (var old = EventRuntime.Open(db, new AppLog(dir.File("o1.log")), Quiet))
        {
            old.AttachTagList(tagMap);
            old.Db.AddUnassigned(new UnassignedRead(0, extra, "Finish", "10K:5K", D.ToLowerInvariant(), G10.AddMinutes(55), "ReaderData\\Finish-FSLS.txt",
                "\"10K:5K\" adlı mesafe yok", DateTime.UtcNow, false));
            old.Db.SetSetting(EventRuntime.ProcessingVersionKey, "0");
            Assert.Equal(0, Results(old).Gun);
            var before = RaceIntegrity.Run(old);
            Assert.Contains(before.Findings, f => f.Title.StartsWith("KRİTİK", StringComparison.Ordinal));
            Assert.Contains(before.Findings, f => f.Stage == 2 && f.Level == IntegrityLevel.Problem && f.SafeFix);
            raw = old.Db.RawCount;
        }
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o2.log")), Quiet);
        var p = rt.LastProcessing;
        Assert.NotNull(p);
        output.WriteLine(p!.ToText());
        Assert.False(p.Pending);
        Assert.True(File.Exists(Path.Combine(folder, p.BackupPath!)));
        Assert.Equal(EventRuntime.ProcessingVersion, rt.StoredProcessingVersion);
        var (gun, _, chips) = Results(rt);
        Assert.Equal(4, chips);
        Assert.Equal(4, gun);                                                  // D'nin Finish okuması güncel kuralla (mesafe listesi) atandı
        Assert.True(rt.Db.RawCount >= raw + 1);
        Assert.Equal(0, rt.Db.CountUnassigned());
        var after = RaceIntegrity.Run(rt);
        Assert.DoesNotContain(after.Findings, f => f.Title.StartsWith("KRİTİK", StringComparison.Ordinal));
        Assert.True(after.AutoFixed > 0);
        Assert.True(after.NeedsAttention);                                     // otomatik düzeltme yapıldı → kullanıcıya bir kez gösterilir

        // Aynı sürümle yeniden açılış: yeniden işleme yok, gereksiz bildirim yok.
        await rt.DisposeAsync();
        await using var again = EventRuntime.Open(db, new AppLog(dir.File("o3.log")), Quiet);
        Assert.Null(again.LastProcessing);
        Assert.False(RaceIntegrity.Run(again).NeedsAttention);
    }

    [Fact]
    public async Task Kesinlesmis_sonucta_degisiklik_onaysiz_uygulanmaz()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, tagMap: null);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        string tagMap = dir.File("TagMap.txt");
        File.WriteAllLines(tagMap, ["Num;Tag", $"1;{A}", $"2;{B}", $"3;{C}"]);
        await using (var old = EventRuntime.Open(db, new AppLog(dir.File("o1.log")), Quiet))
        {
            old.AttachTagList(tagMap);
            old.Db.SetSetting(EventRuntime.ProcessingVersionKey, "0");
            old.SetResultsFinal(true);
        }
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o2.log")), Quiet);
        Assert.True(rt.LastProcessing is { Pending: true });
        Assert.Equal(0, Results(rt).Gun);                                      // hiçbir şey değişmedi
        Assert.Equal(0, rt.StoredProcessingVersion);
        Assert.Contains(RaceIntegrity.Run(rt).Findings, f => f.Title.Contains("onay bekliyor", StringComparison.Ordinal));
        var applied = rt.ReprocessIfNeeded(force: true, approveFinal: true);   // kullanıcı onayı
        Assert.NotNull(applied);
        Assert.Equal(3, Results(rt).Gun);
        Assert.True(rt.ResultsFinal);                                          // kesinleştirme işareti değişmez
    }

    [Fact]
    public async Task Adsiz_yerel_reader_kayitlari_icerikle_ortak_halı_dogrulanir()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"], namedFiles: false);
        string rd = Path.Combine(folder, "ReaderData");
        // Yerel reader'ın dönen kayıt dosyaları (adında / satırında nokta yok): start anı ve finish
        File.WriteAllLines(Path.Combine(rd, "Reader 10.0.0.5 1.txt"), [R(1, A, G10.AddSeconds(30)), R(1, B, G10.AddSeconds(40)), R(1, D, G10.AddSeconds(45)), R(1, C, G5.AddSeconds(20))]);
        File.WriteAllLines(Path.Combine(rd, "Reader 10.0.0.5 2.txt"), [R(1, A, G10.AddMinutes(46)), R(1, B, G10.AddMinutes(52)), R(1, C, G5.AddMinutes(27))]);
        // Uzak istasyon: adlı ara nokta okumaları
        File.WriteAllLines(Path.Combine(rd, "RemoteStations.txt"),
            [R(1, A, G10.AddMinutes(20)) + ";CP1", R(1, B, G10.AddMinutes(23)) + ";CP1", R(1, D, G10.AddMinutes(25)) + ";CP1", R(1, C, G5.AddMinutes(12)) + ";CP1"]);
        foreach (string f in Directory.GetFiles(rd)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        Assert.All(rt.Engine.Races, r => Assert.Equal(StartFinishLayout.Shared, r.Layout));
        var (gun, mat, _) = Results(rt);
        Assert.Equal(3, gun);                                                  // D yalnızca start + CP1: finish yok
        Assert.Equal(3, mat);
        Assert.Null(rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "4").Id)!.GunTime);
        Assert.Equal(0, rt.Db.CountUnassigned());
    }

    [Fact]
    public async Task Ara_nokta_kopyasi_olan_adsiz_kaynak_ortak_hali_sayilmaz()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        string rd = Path.Combine(folder, "ReaderData");
        // Seri port kaydı: CP1 okumalarının ham kopyası + CP1'den sonra bir okuma (start kanıtı yok)
        File.WriteAllLines(Path.Combine(rd, "Reader 10.0.0.9 1.txt"), [R(1, A, G10.AddMinutes(20), 9), R(1, B, G10.AddMinutes(22), 9), R(1, A, G10.AddMinutes(30), 9)]);
        File.SetLastWriteTimeUtc(Path.Combine(rd, "Reader 10.0.0.9 1.txt"), DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        var report = EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        foreach (string n in report.Notes) output.WriteLine(n);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        Assert.All(rt.Engine.Races, r => Assert.NotEqual(StartFinishLayout.Shared, r.Layout));
        Assert.Contains(report.Notes, n => n.Contains("doğrulamadı", StringComparison.Ordinal));
        Assert.Equal(3, Results(rt).Gun);                                      // adlı dosyalardaki sonuçlar değişmedi
        Assert.True(rt.Db.CountUnassigned() >= 1);                             // 30. dk okuması atanamayan (nokta tahmin edilmez)
    }

    [Fact]
    public async Task Elle_kayit_bicimi_nokta_adiyla_gecis_uretmez_atanamayan_saklanir()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        File.WriteAllLines(Path.Combine(folder, "ReaderData", "NotManualTags.txt"), [$"aa99{D}qqqq2604120950005fqq;Finish"]);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "ReaderData", "NotManualTags.txt"), DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        Assert.Null(rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "4").Id)!.GunTime);
        var u = Assert.Single(rt.GetUnassignedReads());
        Assert.Contains("anlamı doğrulanmadı", u.Reason);
        Assert.Equal("Finish", u.PointName);
    }

    [Fact]
    public async Task Eski_sonuc_listesiyle_karsilastirma_farklari_gizlemez()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        File.WriteAllLines(Path.Combine(folder, "QuickExport.csv"),
        [
            "Pl;Bib;Name;Distance;Affiliation;Category;GunTime;Result;FLap;Start;CP1;Finish",
            "1;1;x;10K;;;0:45:00;0:44:40;;0:00:20;0:20:00;0:45:00",
            "2;2;x;10K;;;0:49:00;0:49:35;;0:00:25;0:22:00;0:49:00",               // Gun 1 dk farklı
            "DQ;4;x;10K;;;;;;;;",                                                  // eski DQ, YBT'de durum yok
            "1;3;x;5K;;;0:28:00;0:27:45;;0:00:15;0:12:00;0:28:00",
        ]);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "QuickExport.csv"), DateTime.UtcNow.AddMinutes(-5));
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        var c = rt.CompareWithLegacyFile();
        Assert.NotNull(c);
        output.WriteLine(c!.ToText());
        Assert.Equal((3, 3), (c.OldFinishers, c.YbtFinishers));
        Assert.Equal((2, 1), (c.GunSame, c.GunDifferent));
        Assert.Equal(1, c.StatusDifferent);
        Assert.Equal(3, c.RankCompared);
        Assert.True(c.SplitCompared >= 9);
        Assert.True(c.SplitSame < c.SplitCompared);                            // farklı Finish değeri gizlenmez
        Assert.Equal(TimeSpan.FromMinutes(50), rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "2").Id)!.GunTime); // YBT değeri eşitlenmez
    }

    [Theory]
    [InlineData("Bu yarışın dereceleri neden gelmedi?", AssistantIntent.WhyNoResults)]
    [InlineData("Bütün yarış verilerini kontrol et.", AssistantIntent.IntegrityCheck)]
    [InlineData("İşlenmeyen reader kayıtlarını bul.", AssistantIntent.UnprocessedReads)]
    [InlineData("Eksik dereceleri yeniden hesapla.", AssistantIntent.SafeRepair)]
    [InlineData("ReaderData dosyalarını tekrar değerlendir.", AssistantIntent.SafeRepair)]
    [InlineData("Chip eşleştirmelerini kontrol et.", AssistantIntent.ChipCheck)]
    [InlineData("Yarıştaki bütün veri hatalarını göster.", AssistantIntent.ShowErrors)]
    [InlineData("Güvenli şekilde düzeltilebilen hataları düzelt.", AssistantIntent.SafeRepair)]
    [InlineData("Eski program sonuçlarıyla YBT sonuçlarını karşılaştır.", AssistantIntent.CompareLegacy)]
    [InlineData("Yarıştaki bütün uyarıları kontrol et.", AssistantIntent.Audit)]                 // Revizyon 26 komutları değişmedi
    [InlineData("Mükerrer chip kayıtlarını bul.", AssistantIntent.Duplicates)]
    [InlineData("Reader bağlantılarını kontrol et.", AssistantIntent.ReaderCheck)]
    public void Asistan_komutlari_taninir(string text, AssistantIntent intent)
    {
        Assert.Equal(intent, AssistantParser.Parse(text, [], []).Intent);
    }

    [Fact]
    public async Task Asistan_gercek_veriden_yanit_verir_guvenli_duzeltme_onayla_uygulanir()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, tagMap: null);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        string tagMap = dir.File("TagMap.txt");
        File.WriteAllLines(tagMap, [$"1,{A}", $"2,{B}", $"3,{C}"]);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        rt.AttachTagList(tagMap);                                              // kayıtlı ama bağlanmamış Tag List (önceki sürüm durumu)
        long raw = rt.Db.RawCount;
        var why = rt.Assistant.Ask("Bu yarışın dereceleri neden gelmedi?").Text;
        output.WriteLine(why);
        Assert.Contains("Hiç derece yok", why);
        Assert.Contains("Tag List bağlanmamış", why);
        var check = rt.Assistant.Ask("Bütün yarış verilerini kontrol et.").Text;
        Assert.Contains("Eşleşen chip: 0", check);
        var preview = rt.Assistant.Ask("Güvenli şekilde düzeltilebilen hataları düzelt.");
        Assert.NotNull(preview.Preview);
        Assert.Equal(0, Results(rt).Gun);                                      // önizleme hiçbir şey değiştirmez
        Assert.Contains("yedeği alınır", preview.Preview!.Details);
        var done = rt.Assistant.Confirm(preview.Preview.Id);
        output.WriteLine(done.Text);
        Assert.True(done.Changed);
        Assert.Equal(3, Results(rt).Gun);
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Contains("bulunamadı", rt.Assistant.Ask("Güvenli şekilde düzeltilebilen hataları düzelt.").Text); // ikinci kez: yapılacak yok
        Assert.Contains("bulunamadı", rt.Assistant.Ask("Eski program sonuçlarıyla YBT sonuçlarını karşılaştır.").Text); // QuickExport yok
    }

    [Fact]
    public async Task Denetim_yalnizca_okur()
    {
        using var dir = new TempDir();
        string folder = dir.File("YBT\\Etap");
        WriteFolder(folder, ["Num,Tag", $"1,{A}", $"2,{B}", $"3,{C}", $"4,{D}"]);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        EventRuntime.CreateFromLegacyFolder(folder, db, new AppLog(dir.File("l.log")), Quiet);
        await using var rt = EventRuntime.Open(db, new AppLog(dir.File("o.log")), Quiet);
        long raw = rt.Db.RawCount, un = rt.Db.CountUnassigned();
        var guns = rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)?.GunTime).ToList();
        var r = RaceIntegrity.Run(rt);
        Assert.Equal(18, RaceIntegrity.Stages.Count);
        Assert.Equal(12, r.CounterRows().Count);
        Assert.Contains("AŞAMALAR", r.ToText());
        Assert.Equal(raw, rt.Db.RawCount);
        Assert.Equal(un, rt.Db.CountUnassigned());
        Assert.Equal(guns, rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)?.GunTime).ToList());
        Assert.False(r.NeedsAttention);                                        // sorun yok → gereksiz pencere yok
    }
}
