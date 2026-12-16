using Ybt.Agent.Core;
using Ybt.Agent.Core.Pairing;

namespace Agent.Tests;

/// <summary>
/// Revizyon 103: saha bilgisayarının YEREL "GEÇEN SPORCU" sayacı (<see cref="PassedCounter"/>) — saf kurallar ve yerel veritabanından yeniden sayım.
/// Sonuç motoru değildir: yalnızca "kayıtlı sporcu, mesafesi başladıktan sonra bu noktadan geçti mi".
/// </summary>
public sealed class Revizyon103GecenSporcuSayimTests
{
    private const string Race = "yaris-103";
    private const string P10 = Race + "/p10", PSf = Race + "/p1", PStart = Race + "/p0";

    private static TaskDistance Distance(string uid, string name, string? start, params TaskPoint[] points) =>
        new($"{Race}/{uid}", name, 0, false, start, null, 1, points);

    private static ChipMapAthlete A(string key, string distance, params string[] chips) => new(key, $"{Race}/{distance}", null, chips);

    private static long _id;

    private static PassedRead R(string chip, string time, string point = P10, string attempt = "") => new(Interlocked.Increment(ref _id), chip, time, point, attempt);

    private static int? CountOf(LocalPassedResult r, string distance, string role) => r.Items.Single(i => i.Distance == distance && i.Role == role).Count;

    [Fact]
    public void Ayni_sporcu_birden_cok_chip_cok_okuma_iki_reader_tek_sayilir_bilinmeyen_chip_sayilmaz_ham_okuma_ayri()
    {
        var c = new PassedCounter([Distance("d1", "42K", "2026-11-01T09:00:00.000", new TaskPoint(P10, "checkpoint", "10K"))],
            [A("1", "d1", "058003700001", "058003700002"), A("2", "d1", "058003700003")]);
        var reads = new List<PassedRead>();
        // Sporcu 1: 28 kez halıya bastı (aynı noktada iki reader aynı satırı / yakın zamanı okudu) + ikinci chip'i.
        for (int i = 0; i < 28; i++) reads.Add(R("058003700001", $"2026-11-01 09:40:{i:00}.000"));
        reads.Add(R("058003700002", "2026-11-01 09:40:30.500"));
        reads.Add(R("058003700001", "2026-11-01 09:40:00.000"));   // ikinci reader, aynı an
        reads.Add(R("05800370FFFF", "2026-11-01 09:41:00.000"));   // listede olmayan chip
        c.Add(reads);
        var r = c.Result();
        Assert.Equal(1, r.Total);   // 31 okuma ≠ 1 sporcu
        Assert.Equal(1, CountOf(r, "42K", "checkpoint"));
        c.Add([R("058003700003", "2026-11-01 09:42:00.000")]);
        Assert.Equal(2, c.Result().Total);
        c.Add([R("058003700003", "2026-11-01 09:43:00.000"), R("058003700002", "2026-11-01 09:44:00.000")]);
        Assert.Equal(2, c.Result().Total);   // yeniden okuma sayıyı artırmaz
        Assert.Equal(_id, c.LastReadId);
    }

    [Fact]
    public void Uc_mesafe_farkli_startlar_baslamamis_mesafe_sayilmaz_start_oncesi_okuma_sayilmaz_grup_starti_uygulanir()
    {
        var d42 = Distance("d1", "42K", "2026-11-01T09:00:00.000", new TaskPoint(P10, "checkpoint", "10K"));
        var d21 = new TaskDistance($"{Race}/d2", "21K", 0, false, "2026-11-01T09:30:00.000", [new TaskGroupStart("ELİT", "2026-11-01T09:20:00.000")], 1,
            [new TaskPoint(P10, "checkpoint", "10K")]);
        var d10 = Distance("d3", "10K", null, new TaskPoint(P10, "finish", "10K"));
        var c = new PassedCounter([d42, d21, d10],
        [
            A("42-a", "d1", "000000000001"), A("42-b", "d1", "000000000002"),
            A("21-a", "d2", "000000000003"), new ChipMapAthlete("21-elit", $"{Race}/d2", "ELİT", ["000000000004"]),
            A("10-a", "d3", "000000000005"),
        ]);
        c.Add(
        [
            R("000000000001", "2026-11-01 09:40:00.000"),
            R("000000000002", "2026-11-01 08:59:57.000"),   // 42K startından 3 sn önce → sayılmaz
            R("000000000003", "2026-11-01 09:25:00.000"),   // 21K startından (09:30) önce → sayılmaz
            R("000000000004", "2026-11-01 09:25:00.000"),   // ELİT grubu 09:20'de başladı → sayılır
            R("000000000005", "2026-11-01 09:50:00.000"),   // 10K başlamadı → sayılmaz
        ]);
        var r = c.Result();
        Assert.Equal(1, CountOf(r, "42K", "checkpoint"));
        Assert.Equal(1, CountOf(r, "21K", "checkpoint"));
        Assert.Equal(0, CountOf(r, "10K", "finish"));
        Assert.Equal(2, r.Total);
        Assert.Equal(["10K"], r.NotStarted);
        Assert.False(r.Items.Single(i => i.Distance == "10K").Started);

        // 42K startından 1 sn önce (tolerans 2 sn) → sayılır.
        c.Add([R("000000000002", "2026-11-01 08:59:59.000")]);
        Assert.Equal(2, CountOf(c.Result(), "42K", "checkpoint"));

        // 10K startı sonradan geldi: sayaç yeni girdilerle kurulur ve AYNI okumalardan sayar (okuma kaybolmaz).
        var all = new List<PassedRead> { R("000000000005", "2026-11-01 09:50:00.000") };
        var c2 = new PassedCounter([d42, d21, d10 with { OfficialStart = "2026-11-01T09:45:00.000" }], [A("10-a", "d3", "000000000005")]);
        c2.Add(all);
        Assert.Equal(1, CountOf(c2.Result(), "10K", "finish"));
        Assert.Empty(c2.Result().NotStarted);
    }

    [Fact]
    public void Ortak_start_finish_min_lap_ile_ayrilir_min_lap_yoksa_finish_sayilamaz_saf_start_noktasi()
    {
        TaskDistance Shared(int minLap) => new($"{Race}/d1", "5K", minLap, true, "2026-11-01T09:00:00.000", null, 1,
            [new TaskPoint(PSf, "start", "Start / Finish"), new TaskPoint(PSf, "finish", "Start / Finish")]);
        ChipMapAthlete[] map = [A("1", "d1", "000000000001"), A("2", "d1", "000000000002")];
        PassedRead[] reads =
        [
            R("000000000001", "2026-11-01 09:00:03.000", PSf),   // start geçişi
            R("000000000002", "2026-11-01 09:00:05.000", PSf),
            R("000000000001", "2026-11-01 09:21:00.000", PSf),   // 21. dk: finish (Min Lap 10 dk)
            R("000000000002", "2026-11-01 09:04:00.000", PSf),   // Min Lap dolmadan ikinci okuma: hâlâ START bölgesi, finish DEĞİL
        ];
        var c = new PassedCounter([Shared(600)], map);
        c.Add(reads);
        var r = c.Result();
        Assert.Equal(2, CountOf(r, "5K", "start"));
        Assert.Equal(1, CountOf(r, "5K", "finish"));
        Assert.Equal(1, r.Total);   // mesafenin birincil yuvası FINISH
        Assert.Equal(0, r.Uncountable);

        // Min Lap tanımsız: START ile FINISH ayrılamaz → FINISH "sayılamadı" (uydurulmaz); toplam START'tan.
        var c0 = new PassedCounter([Shared(0)], map);
        c0.Add(reads);
        var r0 = c0.Result();
        Assert.Null(CountOf(r0, "5K", "finish"));
        Assert.Equal(1, r0.Uncountable);
        Assert.Contains("Min Lap", r0.Items.Single(i => i.Role == "finish").Problem, StringComparison.Ordinal);
        Assert.Equal(2, r0.Total);

        // Ayrı START noktası: startın 2 sn öncesinden itibaren.
        var cs = new PassedCounter([new TaskDistance($"{Race}/d1", "5K", 600, false, "2026-11-01T09:00:00.000", null, 1, [new TaskPoint(PStart, "start", "START")])], map);
        cs.Add([R("000000000001", "2026-11-01 08:59:58.500", PStart), R("000000000002", "2026-11-01 08:59:50.000", PStart)]);
        Assert.Equal(1, CountOf(cs.Result(), "5K", "start"));
    }

    [Fact]
    public void Yaris_sifirlaninca_yalnizca_guncel_denemenin_okumalari_sayilir()
    {
        var d = new TaskDistance($"{Race}/d1", "42K", 0, false, "2026-11-01T10:00:00.000", null, 2, [new TaskPoint(P10, "checkpoint", "10K")]);
        var c = new PassedCounter([d], [A("1", "d1", "000000000001"), A("2", "d1", "000000000002"), A("3", "d1", "000000000003")]);
        c.Add(
        [
            R("000000000001", "2026-11-01 10:05:00.000", attempt: "42K:1"),          // eski deneme (sıfırlama öncesi)
            R("000000000002", "2026-11-01 10:05:00.000", attempt: "10K:1;42K:2"),    // güncel deneme
            R("000000000003", "2026-11-01 10:06:00.000", attempt: ""),               // imzasız = 1. deneme
        ]);
        Assert.Equal(1, c.Result().Total);
        Assert.Equal(2, PassedCounter.AttemptOf("10K:1;42K:2", "42K"));
        Assert.Equal(1, PassedCounter.AttemptOf("10K:3", "42K"));
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public void Yeniden_baslatmada_yerel_veritabanindan_ayni_sayi_cevrimdisi_calisir_ham_okuma_degismez()
    {
        using var root = new TempRoot();
        var store = new LocalStore(root.Paths);
        store.Initialize();
        var d = Distance("d1", "42K", "2026-11-01T09:00:00.000", new TaskPoint(P10, "checkpoint", "10K"));
        ChipMapAthlete[] map = [A("1", "d1", "000000000001", "000000000009"), A("2", "d1", "000000000002")];
        var now = DateTime.UtcNow;
        store.AppendReads(
        [
            new ChipRow("r-1", "raw-1", "000000000001", "2026-11-01 09:40:00.000", now, Race, P10, "42K:1"),
            new ChipRow("r-2", "raw-2", "000000000001", "2026-11-01 09:40:00.100", now, Race, P10, "42K:1"),   // ikinci reader
            new ChipRow("r-1", "raw-3", "000000000009", "2026-11-01 09:40:01.000", now, Race, P10, "42K:1"),   // aynı sporcunun 2. chip'i
            new ChipRow("r-1", "raw-4", "000000000002", "2026-11-01 09:41:00.000", now, "baska-yaris", P10, "42K:1"),   // başka yarış
            new ChipRow("r-1", "bozuk", "", "", now, Race, P10, "42K:1"),   // chip kaydı değil
        ]);
        static int Count(LocalStore s, TaskDistance d, ChipMapAthlete[] map)
        {
            var c = new PassedCounter([d], map);
            while (s.ReadsForCount(Race, c.LastReadId, 2) is { Count: > 0 } batch) c.Add(batch);   // küçük paketlerle (imleç doğru ilerler)
            return c.Result().Total;
        }
        Assert.Equal(1, Count(store, d, map));
        store.AppendReads([new ChipRow("r-1", "raw-5", "000000000002", "2026-11-01 09:42:00.000", now, Race, P10, "42K:1")]);
        // "Yeniden başlatma": yeni depo nesnesi + yeni sayaç, aynı dosya → aynı sonuç (sunucu yok).
        var reopened = new LocalStore(root.Paths);
        reopened.Initialize();
        Assert.Equal(2, Count(reopened, d, map));
        Assert.Equal(4, reopened.Reads(Race, 10, "42K:1").Count);   // ham okumalar olduğu gibi (bu yarışın chip kayıtları)
    }
}
