using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 96: Web Admin "Canlı Veriler" için YBT.exe canlı anlık görüntüsü — motorun RESMİ geçişleri (kaynaklı), sporcu / chip eşleşmesi;
/// telefon / e-posta / doğum tarihi YOK; tahmini geçiş YOK; gönderim ayrı uç nokta (web sonuçlarına / yayına dokunmaz). SENTETİK yarış, sahte HTTP.
/// </summary>
public sealed class Revizyon96CanliVeriTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string SendKey = "ybt_gonderme_0123456789abcdef";
    private const string Uid = "AAAAAAAA-0000-0000-0000-000000000096";
    private static readonly DateTime Gun = new(2026, 12, 20, 9, 0, 0);

    private static string Chip(string bib) => "0580000" + bib.PadLeft(5, '0');

    /// <summary>10K: Start, 5K, Finish. 1: üç nokta; 2: 5K'yı kaçırdı; 3: chip'siz (kayıtlı, start almadı).</summary>
    private static EventRuntime Create(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Sentetik 96", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 120));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(race.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
        var pts = rt.GetCourse(race.Id).Points.Select(p => p.Point).ToList();
        var readers = pts.Select((p, i) => rt.SaveReader(new ReaderConfig(0, p.Name + "-1", "10.0.0." + (10 + i), 10000 + i, p.Id, false,
            ComputerName: p.Id == fin ? "" : "Saha PC " + i)).Config.Id).ToArray();
        var lines = pts.Select(_ => new List<string>()).ToArray();
        void Add(string bib, string chip, params (int Slot, double Min)[] reads)
        {
            rt.SaveAthlete(new Athlete(0, bib, chip, "Ad" + bib, "Soyad" + bib, race.Id, "TUR", "Kulüp", "E", "30-34", null, "1990-05-17",
                Email: $"kisi{bib}@example.com", Phone: "0532000000" + bib, City: "Gizliİl", MiddleName: "Orta" + bib));
            foreach (var (slot, min) in reads) lines[slot].Add(IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, Gun.AddMinutes(min)));
        }
        Add("1", Chip("1"), (0, 0.1), (1, 20.5), (2, 40.25));
        Add("2", Chip("2"), (0, 0.2), (2, 45));
        Add("3", "");
        rt.SetGun(race.Id, Gun, "test");
        for (int i = 0; i < pts.Count; i++)
        {
            string path = dir.File($"r96-{i}.txt");
            File.WriteAllLines(path, lines[i]);
            rt.ImportPassFile(path, readers[i]);
        }
        rt.RecalculateNow();
        return rt;
    }

    [Fact]
    public async Task Anlik_goruntu_resmi_gecisler_kaynakli_kisisel_bilgi_ve_tahmin_icermez()
    {
        using var dir = new TempDir();
        await using var rt = Create(dir);
        var body = LiveSnapshotBuilder.Build(rt, Uid, 7);
        string json = JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("example.com", json, StringComparison.Ordinal);
        Assert.DoesNotContain("0532000000", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1990-05-17", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Gizliİl", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"email\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("estimated", json, StringComparison.Ordinal);

        string uid = Uid.ToLowerInvariant();
        Assert.Equal(7, body.Revision);
        Assert.Equal((int)Math.Round(rt.Engine.CrossingGap.TotalSeconds), body.CrossingGapSeconds);
        var d = Assert.Single(body.Distances);
        Assert.Equal(120, d.MinLapSeconds);
        Assert.StartsWith(uid + "/d", d.Uid, StringComparison.Ordinal);

        var a1 = body.Athletes.Single(a => a.Bib == "1");
        Assert.Equal("Ad1 Orta1 Soyad1", a1.Name);
        Assert.Equal([Chip("1")], a1.Chips);
        Assert.Equal("2026-12-20T09:00:00.000", a1.OfficialStart);
        Assert.Equal(d.Uid, a1.DistanceUid);
        var course = rt.GetCourseRows(rt.Engine.Races.Single().Id);
        Assert.Equal(course.Select(r => $"{uid}/p{r.Point.Id}"), a1.Passes.Select(p => p.PointUid));
        Assert.All(a1.Passes, p => Assert.Equal("chip", p.Source));
        // Derece = resmi starttan (motorun CourseSplits'i; ms korunur)
        var r1 = rt.Engine.GetResult(rt.Engine.Athletes.Single(a => a.Bib == "1").Id)!;
        Assert.Equal(r1.CourseSplits!.Select(t => (long)Math.Round(t!.Value.TotalMilliseconds)), a1.Passes.Select(p => p.GunMs));
        Assert.Equal(40.25 * 60_000, a1.Passes[^1].GunMs, 0);

        // 5K'yı kaçıran sporcu: o nokta için geçiş UYDURULMAZ.
        var a2 = body.Athletes.Single(a => a.Bib == "2");
        Assert.Equal(2, a2.Passes.Count);
        Assert.DoesNotContain(a2.Passes, p => p.PointUid == $"{uid}/p{course[1].Point.Id}");
        // Chip'siz sporcu: boş chip listesi, geçiş yok.
        var a3 = body.Athletes.Single(a => a.Bib == "3");
        Assert.Empty(a3.Chips);
        Assert.Empty(a3.Passes);

        // Parmak izi revizyondan bağımsız: aynı içerik = aynı iz (yeniden gönderilmez).
        Assert.Equal(LiveSnapshotBuilder.Fingerprint(body), LiveSnapshotBuilder.Fingerprint(LiveSnapshotBuilder.Build(rt, Uid, 8)));
    }

    // ------------------------------------------------------------------ gönderim (sahte HTTP)

    private sealed class Fake(Func<int, HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body, string? Auth)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct),
                request.Headers.Authorization?.Parameter));
            return respond(Seen.Count, request);
        }
    }

    private sealed class Pass(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => _invoker.SendAsync(request, ct);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Gonderim_ayri_uc_nokta_yaris_anahtariyla_404_tanim_gondermez_hata_firlatmaz()
    {
        using var dir = new TempDir();
        await using var rt = Create(dir);
        var fake = new Fake((n, _) => n switch
        {
            1 => Json(HttpStatusCode.OK, "{\"accepted\":true,\"revision\":7}"),
            2 => Json(HttpStatusCode.NotFound, "{\"error\":\"Yarış merkezi sunucuda yok; önce yarış tanımı gönderilmeli.\"}"),
            _ => throw new HttpRequestException("bağlantı reddedildi"),
        });
        var sync = new CentralInventorySync(dir.Path, null, () => new Pass(fake));
        sync.Secrets.Save(CentralRaceClient.SendKeySlot(Url), SendKey);
        var body = LiveSnapshotBuilder.Build(rt, Uid, CentralRaceClient.NextLiveRevision(Uid));

        var ok = await CentralRaceClient.SendLiveAsync(sync, Url, Uid, body);
        Assert.True(ok.Ok, ok.Problem);
        Assert.True(ok.Accepted);
        var (method, path, sent, auth) = fake.Seen[0];
        Assert.Equal("PUT", method);
        Assert.Equal($"/api/v1/races/{Uid.ToLowerInvariant()}/live", path);
        Assert.Equal(SendKey, auth);
        Assert.Contains(Chip("1"), sent, StringComparison.Ordinal);
        Assert.DoesNotContain("example.com", sent, StringComparison.Ordinal);

        // Yarış merkezde yok: tanım GÖNDERİLMEZ (tek istek), NotFound bildirilir.
        var missing = await CentralRaceClient.SendLiveAsync(sync, Url, Uid, body);
        Assert.False(missing.Ok);
        Assert.True(missing.NotFound);
        Assert.Equal(2, fake.Seen.Count);
        Assert.All(fake.Seen, s => Assert.EndsWith("/live", s.Path, StringComparison.Ordinal));

        // Ağ hatası: fırlatmaz.
        var down = await CentralRaceClient.SendLiveAsync(sync, Url, Uid, body);
        Assert.False(down.Ok);
        Assert.False(string.IsNullOrEmpty(down.Problem));

        // Revizyon her zaman artar (eski gönderim yeniyi ezemez).
        long r1 = CentralRaceClient.NextLiveRevision(Uid), r2 = CentralRaceClient.NextLiveRevision(Uid);
        Assert.True(r2 > r1);
    }

    [Fact]
    public void Otomatik_gonderim_yalnizca_gercek_yarista_ve_merkeze_gonderilmis_yarista()
    {
        string src = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Timing.Desktop", "MainViewModel.Revision96.cs"));
        Assert.Contains("rt is not { DataClass: DataClass.Real }", src, StringComparison.Ordinal);   // simülasyon merkeze göndermez
        Assert.Contains("rt.CentralRaceUid is null", src, StringComparison.Ordinal);
        Assert.Contains("CentralConfigured", src, StringComparison.Ordinal);
        Assert.DoesNotContain("SendResultsAsync", src, StringComparison.Ordinal);                  // web sonuç yayını değişmez
        Assert.DoesNotContain("UploadAsync", src, StringComparison.Ordinal);                       // yarış tanımı kendiliğinden gönderilmez
        string vm = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Timing.Desktop", "MainViewModel.cs"));
        Assert.Contains("LiveSnapshotTick();", vm, StringComparison.Ordinal);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var d = new FileInfo(source).Directory;
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "TimingControlCenter.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("Kaynak kökü bulunamadı.");
    }
}
