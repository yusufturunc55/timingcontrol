using System.Net;
using System.Text.Json;
using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>
/// Revizyon 99: saha Client'ının GEÇEN SPORCU sayacı. Sunucu sonuç hesaplamaz: sayım YALNIZCA ana YBT.exe'nin canlı anlık görüntüsündeki resmi
/// geçişlerden (bellek içi sunucu; gerçek PostgreSQL: Docker testi).
/// </summary>
public sealed partial class WebAdminTests
{
    private static object Pass99(string point, long gunMs, string role, string source = "chip") => new { pointUid = $"{RaceUid}/{point}", gunMs, source, role };

    private static object Athlete99(string key, string status, string[] chips, params object[] passes) => new
    {
        key, bib = key, name = "Sporcu " + key, distanceUid = $"{RaceUid}/d1", status, officialStart = "2026-12-20T09:00:00.000", chips, passes,
    };

    private static object Snapshot99(long revision, int attempt, params object[] athletes) => new
    {
        revision, crossingGapSeconds = 5, distances = new[] { new { uid = $"{RaceUid}/d1", name = "42K", minLapSeconds = 0, attempt }, new { uid = $"{RaceUid}/d2", name = "15K", minLapSeconds = 0, attempt = 1 } },
        athletes,
    };

    [Fact]
    public async Task Revizyon99_heartbeat_gecen_sporcuyu_YBT_anlik_goruntusunden_verir_okuma_sayisindan_bagimsiz()
    {
        var (app, admin, dev) = await StartPairingAsync();
        await using var _ = app;
        var (race, reader, device, raceKey) = await SetupLive96(admin, dev);
        Assert.Equal(HttpStatusCode.OK, await State(admin, "active"));

        // Anlık görüntü yok: sayı uydurulmaz.
        var b0 = await Beat96(dev, device, null, Rs(reader, true, true));
        Assert.Equal(JsonValueKind.Null, b0.GetProperty("passedAthletes").ValueKind);

        // Aynı sporcunun chip'i 28 kez okundu → YBT'de TEK resmi geçiş; ikinci chip'i olan sporcu tek; manuel, tahmini (gönderilmez), DQ sayılmaz.
        object[] reads = [.. Enumerable.Range(1, 28).Select(i => Read96(i, reader, ChipA, $"2026-12-20 09:15:{i:00}.000", "raw-a-" + i))];
        Assert.Equal(28, (await Raw(dev, HttpMethod.Post, "/api/v1/device/reads", new { reads }, device)).Body.GetProperty("stored").GetInt32());
        var snap = Snapshot99(1, 1,
            Athlete99("1", "running", [ChipA], Pass99("p2", 900_000, "checkpoint")),
            Athlete99("2", "running", [ChipB, "058003700003"], Pass99("p2", 910_000, "checkpoint")),
            Athlete99("3", "running", ["058003700004"], Pass99("p2", 920_000, "checkpoint", "manual")),
            Athlete99("4", "dq", ["058003700005"], Pass99("p2", 930_000, "checkpoint")),
            Athlete99("5", "running", ["058003700006"]));
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap, raceKey)).Res.StatusCode);
        var b1 = (await Beat96(dev, device, null, Rs(reader, true, true))).GetProperty("passedAthletes");
        Assert.Equal(2, b1.GetProperty("total").GetInt32());
        var item = b1.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("distance").GetString() == "42K");
        Assert.Equal("checkpoint", item.GetProperty("role").GetString());
        Assert.Equal(1, item.GetProperty("attempt").GetInt32());
        Assert.Equal(1, b1.GetProperty("revision").GetInt64());

        // DQ kaldırıldı (Normal) → sayaç güncellenir.
        snap = Snapshot99(2, 1,
            Athlete99("1", "running", [ChipA], Pass99("p2", 900_000, "checkpoint")),
            Athlete99("2", "running", [ChipB], Pass99("p2", 910_000, "checkpoint")),
            Athlete99("4", "running", ["058003700005"], Pass99("p2", 930_000, "checkpoint")));
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live", snap, raceKey)).Res.StatusCode);
        Assert.Equal(3, (await Beat96(dev, device, null, Rs(reader, true, true))).GetProperty("passedAthletes").GetProperty("total").GetInt32());

        // Yarış sıfırlandı (merkezde deneme 2), YBT.exe henüz eski denemeyi bildiriyor → eski sayı yeni denemeye KARIŞMAZ (null).
        var reset = await Raw(dev, HttpMethod.Post, $"/api/v1/races/{RaceUid}/official-starts/reset",
            new { resets = new[] { new { distanceUid = $"{RaceUid}/d1", attempt = 2, resetAt = "2026-12-20T10:00:00.000" } } }, raceKey);
        Assert.True(reset.Res.IsSuccessStatusCode, reset.Body.ToString());
        var b2 = (await Beat96(dev, device, null, Rs(reader, true, true))).GetProperty("passedAthletes");
        Assert.Equal(JsonValueKind.Null, b2.GetProperty("total").ValueKind);
        // YBT.exe yeni denemeyi gönderdi (sıfırlamadan sonra geçiş yok) → 0'dan başlar.
        Assert.Equal(HttpStatusCode.OK, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live",
            Snapshot99(3, 2, Athlete99("1", "running", [ChipA])), raceKey)).Res.StatusCode);
        var b3 = (await Beat96(dev, device, null, Rs(reader, true, true))).GetProperty("passedAthletes");
        Assert.Equal(0, b3.GetProperty("total").GetInt32());
        Assert.Equal(2, b3.GetProperty("items")[0].GetProperty("attempt").GetInt32());

        // Geçersiz rol reddedilir.
        Assert.Equal(HttpStatusCode.BadRequest, (await Raw(dev, HttpMethod.Put, $"/api/v1/races/{RaceUid}/live",
            Snapshot99(4, 2, Athlete99("1", "running", [ChipA], Pass99("p2", 1, "baska"))), raceKey)).Res.StatusCode);
        Assert.True(race > 0);
    }

    [Fact]
    public void Revizyon99_ortak_start_finish_rolleri_karismaz_eski_YBT_rolsuz_ortak_halida_sayilmaz()
    {
        string P(string p) => $"{RaceUid}/{p}";
        var def = new RaceDefinition(
        [
            new RaceDistanceDef(P("d1"), "10K", 10000, [new RacePointDef(P("p1"), "Start / Finish", "start", 0), new RacePointDef(P("p3"), "5K", "checkpoint", 5000),
                new RacePointDef(P("p1"), "Start / Finish", "finish", 10000)], SharedStartFinish: true) { Attempt = 1 },
        ]);
        LivePassUpload Pass(string point, string? role, string source = "chip") => new(P(point), 1000, source, role);
        LiveAthleteUpload A(string key, params LivePassUpload[] passes) => new(key, key, key, P("d1"), "running", null, ["c" + key], passes);
        var data = new LiveSnapshotUpload(1, 5, [new LiveDistanceUpload(P("d1"), "10K", 1800, 1)],
        [
            A("1", Pass("p1", "start"), Pass("p3", "checkpoint"), Pass("p1", "finish")),
            A("2", Pass("p1", "start"), Pass("p3", "checkpoint")),
            A("3", Pass("p1", "start")),
        ]);
        var mine = new HashSet<string>([P("p1")], StringComparer.Ordinal);
        var r = PassedAthleteService.Count(def, mine, data, DateTime.UtcNow, 1);
        Assert.Equal(3, r.Items.Single(i => i.Role == "start").Count);
        Assert.Equal(1, r.Items.Single(i => i.Role == "finish").Count);
        Assert.Equal(1, r.Total);   // birincil rol FINISH

        // Eski YBT.exe (rol yok): ortak halıda START / FINISH ayrılamaz → sayı verilmez; tek yuvalı noktada sayılır.
        var old = data with { Athletes = [A("1", Pass("p1", null), Pass("p3", null))] };
        var r2 = PassedAthleteService.Count(def, mine, old, DateTime.UtcNow, 1);
        Assert.Null(r2.Total);
        Assert.All(r2.Items, i => Assert.Null(i.Count));
        var r3 = PassedAthleteService.Count(def, new HashSet<string>([P("p3")], StringComparer.Ordinal), old, DateTime.UtcNow, 1);
        Assert.Equal(1, r3.Total);
    }
}
