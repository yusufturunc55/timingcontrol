using System.Net;
using System.Text;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 91: web sonuçları (YBT.exe tarafı) — StartList "Sıra No" / "İkinci Ad", merkezi sonuç anlık görüntüsü (kişisel bilgi yok, ara geçişler parkur
/// noktalarıyla hizalı, Gun referansı, kaynak, sıralar, DQ / DNS), sonuç gönderimi (yarış yoksa önce tanım, saha görevi / yayımlama yok), ağ kesintisi,
/// herkese açık bağlantı denetimi. SENTETİK yarış, sahte HTTP.
/// </summary>
public sealed class Revizyon91WebSonucTests
{
    private const string Url = "http://127.0.0.1:8089";
    private const string SendKey = "ybt_gonderme_0123456789abcdef";
    private static readonly DateTime Gun = new(2026, 12, 20, 9, 0, 0);

    private static string Chip(string bib) => "0580000" + bib.PadLeft(5, '0');

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private sealed record Setup(EventRuntime Rt, int RaceId);

    /// <summary>10K: Start, 5K, Finish. 1 (E) 40 dk, 2 (K) 45 dk, 3 (E) 50 dk ve 5K'yı kaçırdı, 4 DNS, 5 DQ (zamanı var).</summary>
    private static Setup Create(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Sentetik 91", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SaveRaceInfo("Sentetik 91", Gun.Date, "Test");
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(race.Id, [new(0, "Start", PointKind.Start, 0), new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
        var pts = rt.GetCourse(race.Id).Points.Select(p => p.Point).ToList();
        var readers = pts.Select((p, i) => rt.SaveReader(new ReaderConfig(0, p.Name + "-1", "10.0.0." + (10 + i), 10000 + i, p.Id, false,
            ComputerName: p.Id == fin ? "" : "Saha PC " + i)).Config.Id).ToArray();
        var lines = pts.Select(_ => new List<string>()).ToArray();
        void Add(string bib, string gender, AthleteStatus? st, params (int Slot, double Min)[] reads)
        {
            rt.SaveAthlete(new Athlete(0, bib, Chip(bib), "Ad" + bib, "Soyad" + bib, race.Id, "TUR", "Kulüp", gender, "30-34", st, "1990-05-17",
                Email: $"kisi{bib}@example.com", Phone: "0532000000" + bib, City: "Gizliİl", Town: "Gizliİlçe", SeqNo: "S" + bib, MiddleName: "Orta" + bib));
            foreach (var (slot, min) in reads) lines[slot].Add(Line(Chip(bib), Gun.AddMinutes(min)));
        }
        Add("1", "E", null, (0, 0.1), (1, 20), (2, 40));
        Add("2", "K", null, (0, 0.2), (1, 22), (2, 45));
        Add("3", "E", null, (0, 0.3), (2, 50));
        Add("4", "E", AthleteStatus.Dns);
        Add("5", "E", AthleteStatus.Dsq, (0, 0.1), (1, 18), (2, 35));
        rt.SetGun(race.Id, Gun, "test");
        for (int i = 0; i < pts.Count; i++)
        {
            string path = dir.File($"r91-{i}.txt");
            File.WriteAllLines(path, lines[i]);
            rt.ImportPassFile(path, readers[i]);
        }
        rt.RecalculateNow();
        return new Setup(rt, race.Id);
    }

    [Fact]
    public async Task Anlik_goruntu_kisisel_bilgi_icermez_gecisler_parkurla_hizali_sira_ve_durumlar_dogru()
    {
        using var dir = new TempDir();
        var s = Create(dir);
        await using var rt = s.Rt;
        var body = WebResultsBuilder.Build(rt, "aaaaaaaa-0000-0000-0000-000000000091", 5);
        string json = JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        // telefon, e-posta, doğum tarihi, chip YOK (alan da yok)
        Assert.DoesNotContain("example.com", json, StringComparison.Ordinal);
        Assert.DoesNotContain("0532000000", json, StringComparison.Ordinal);
        Assert.DoesNotContain("1990-05-17", json, StringComparison.Ordinal);
        Assert.DoesNotContain(Chip("1"), json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"email\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"phone\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"chipId\"", json, StringComparison.OrdinalIgnoreCase);

        var d = Assert.Single(body.Distances);
        Assert.Equal(["start", "checkpoint", "finish"], d.Points.Select(p => p.Role));
        Assert.Equal("2026-12-20T09:00:00.000", d.OfficialStart);
        Assert.All(body.Athletes, a => Assert.Equal(d.Points.Select(p => p.Uid), a.Splits.Select(x => x.PointUid)));   // her nokta tek, sırasıyla

        WebAthleteUpload A(string bib) => body.Athletes.Single(a => a.Bib == bib);
        // sıra numarası ile göğüs numarası ayrı
        Assert.Equal(("S1", "Orta1"), (A("1").SeqNo, A("1").MiddleName));
        Assert.Equal(("finished", 2_400_000L, 1, 1), (A("1").Status, A("1").GunMs!.Value, A("1").RankOverall!.Value, A("1").RankGender!.Value));
        Assert.Equal(("finished", 2, 1), (A("2").Status, A("2").RankOverall!.Value, A("2").RankGender!.Value));
        Assert.Equal((3, 2), (A("3").RankOverall!.Value, A("3").RankGender!.Value));
        Assert.Equal(1_200_000L, A("1").Splits[1].GunMs);           // ara geçiş resmi starttan (Gun)
        Assert.Equal("chip", A("1").Splits[1].Source);
        Assert.Equal("chip", A("1").FinishSource);
        Assert.Null(A("3").Splits[1].GunMs);                         // kaçırılan nokta boş
        Assert.Equal(("dns", (long?)null, (int?)null), (A("4").Status, A("4").GunMs, A("4").RankOverall));
        Assert.Equal(("dq", (long?)null, (int?)null), (A("5").Status, A("5").GunMs, A("5").RankOverall));   // DQ derece / sıra yayınlamaz
        Assert.Equal("Gizliİl", A("1").City);   // yetkili sorgu için saklanır; herkese açık sayfa yayınlamaz (sunucu testi)
        Assert.All(body.Athletes, a => Assert.Contains(a.Verification, new[] { "ok", "review", "invalid" }));
    }

    [Fact]
    public async Task Sira_no_ve_ikinci_ad_StartListten_okunur_kalici_sutunsuz_yeniden_yuklemede_korunur()
    {
        var data = TabularReader.Read(Encoding.UTF8.GetBytes("Sıra No;Bib;Ad;İkinci Ad;Soyad;Mesafe;Kulüp / Kurum;İl;İlçe\n7;101;Ali;Can;Kaya;10K;Koşu Kulübü;Ankara;Çankaya\n"));
        var cols = AthleteSheet.SuggestColumns(data.FirstNonBlank!.Cells);
        Assert.Equal(0, cols[AthleteField.SeqNo]);
        Assert.Equal(1, cols[AthleteField.Bib]);   // sıra numarası göğüs numarası sanılmaz
        Assert.Equal(3, cols[AthleteField.MiddleName]);
        Assert.Equal(6, cols[AthleteField.Club]);
        var sheet = AthleteSheet.Parse(data, true, cols);

        using var dir = new TempDir();
        string path = dir.File(RaceFolder.DbFileName);
        await using (var rt = EventRuntime.CreateNew(path, "r91", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false }))
        {
            rt.ApplyAthleteMatch(rt.PlanAthleteMatch(sheet.Rows));
            var a = rt.Engine.Athletes.Single();
            Assert.Equal(("101", "7", "Can", "Koşu Kulübü", "Ankara", "Çankaya"), (a.Bib, a.SeqNo, a.MiddleName, a.Club, a.City, a.Town));
            // sütunu olmayan yeniden yükleme mevcut değeri silmez
            var data2 = TabularReader.Read(Encoding.UTF8.GetBytes("Bib;Ad;Soyad;Mesafe\n101;Ali;Kaya;10K\n"));
            var sheet2 = AthleteSheet.Parse(data2, true, AthleteSheet.SuggestColumns(data2.FirstNonBlank!.Cells));
            rt.ApplyAthleteMatch(rt.PlanAthleteMatch(sheet2.Rows));
            Assert.Equal(("7", "Can"), (rt.Engine.Athletes.Single().SeqNo, rt.Engine.Athletes.Single().MiddleName));
        }
        await using (var rt = EventRuntime.Open(path, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false }))
        {
            Assert.Equal(("7", "Can"), (rt.Engine.Athletes.Single().SeqNo, rt.Engine.Athletes.Single().MiddleName));
            Assert.Equal(EventDatabase.SchemaVersion.ToString(), rt.Db.GetSetting("schema_version"));
        }
    }

    // ------------------------------------------------------------------ gönderim (sahte HTTP)

    private sealed class Fake(Func<int, HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return respond(Seen.Count, request);
        }
    }

    private sealed class Pass(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => _invoker.SendAsync(request, ct);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string text) => new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private static CentralInventorySync Sync(TempDir dir, HttpMessageHandler handler)
    {
        var sync = new CentralInventorySync(dir.Path, null, () => new Pass(handler));
        sync.Secrets.Save(CentralRaceClient.SendKeySlot(Url), SendKey);
        return sync;
    }

    [Fact]
    public async Task Gecmis_yaris_once_tanim_sonra_sonuc_gonderir_yayimlama_ve_gorev_cagrilmaz_yeniden_gonderim_ayni_kimlik()
    {
        using var dir = new TempDir();
        var s = Create(dir);
        await using var rt = s.Rt;
        var fake = new Fake((n, req) => n switch
        {
            1 => Json(HttpStatusCode.NotFound, "{\"error\":\"Yarış merkezi sunucuda yok; önce yarış tanımı gönderilmeli.\"}"),
            2 => Json(HttpStatusCode.OK, "{\"raceUid\":\"x\",\"revision\":1}"),
            _ => Json(HttpStatusCode.OK, "{\"webId\":1001,\"accepted\":true,\"created\":true,\"revision\":1,\"publication\":\"hidden\"}"),
        });
        var sync = Sync(dir, fake);
        var r = await CentralRaceClient.SendResultsAsync(rt, sync, Url);
        Assert.True(r.Ok, r.Problem);
        Assert.Equal((1001L, true, true, 5), (r.WebId!.Value, r.Accepted, r.DefinitionUploaded, r.Athletes));
        string uid = rt.CentralRaceUid!;
        Assert.Equal([("PUT", $"/api/v1/races/{uid}/results"), ("PUT", $"/api/v1/races/{uid}"), ("PUT", $"/api/v1/races/{uid}/results")],
            fake.Seen.Select(x => (x.Method, x.Path)));
        Assert.DoesNotContain(fake.Seen, x => x.Path.EndsWith("/publish", StringComparison.Ordinal));   // saha görevi dağıtılmaz
        long rev1 = JsonDocument.Parse(fake.Seen[0].Body).RootElement.GetProperty("revision").GetInt64();
        long rev2 = JsonDocument.Parse(fake.Seen[2].Body).RootElement.GetProperty("revision").GetInt64();
        Assert.True(rev2 > rev1);
        Assert.DoesNotContain("example.com", fake.Seen[2].Body, StringComparison.Ordinal);

        // yeniden gönderim: aynı merkezi kimlik, tek istek
        var again = await CentralRaceClient.SendResultsAsync(rt, sync, Url);
        Assert.True(again.Ok);
        Assert.Equal(uid, rt.CentralRaceUid);
        Assert.Equal($"/api/v1/races/{uid}/results", fake.Seen[^1].Path);
        Assert.Equal(4, fake.Seen.Count);
    }

    [Fact]
    public async Task Ag_kesintisi_hata_firlatmaz_eski_gonderim_kabul_edilmezse_bildirilir_simulasyon_gonderilmez()
    {
        using var dir = new TempDir();
        var s = Create(dir);
        await using var rt = s.Rt;
        {
            var down = Sync(dir, new Fake((_, _) => throw new HttpRequestException("bağlantı reddedildi")));
            var r = await CentralRaceClient.SendResultsAsync(rt, down, Url);
            Assert.False(r.Ok);
            Assert.Contains("ulaşılamadı", r.Problem, StringComparison.Ordinal);
            Assert.Null(r.WebId);
        }
        {
            var stale = Sync(dir, new Fake((_, _) => Json(HttpStatusCode.OK, "{\"webId\":1001,\"accepted\":false,\"created\":false,\"revision\":99,\"publication\":\"final\"}")));
            var r = await CentralRaceClient.SendResultsAsync(rt, stale, Url);
            Assert.True(r.Ok);
            Assert.False(r.Accepted);
        }
        {
            var noKey = new CentralInventorySync(dir.Path + "-k", null, () => new Pass(new Fake((_, _) => Json(HttpStatusCode.OK, "{}"))));
            var r = await CentralRaceClient.SendResultsAsync(rt, noKey, Url);
            Assert.False(r.Ok);
            Assert.Contains("eşleştirilmedi", r.Problem, StringComparison.Ordinal);
        }

        using var dir2 = new TempDir();
        await using var sim = EventRuntime.CreateNew(dir2.File(RaceFolder.DbFileName), "sim", DataClass.Sim, new AppLog(dir2.File("log")), new RuntimeOptions { FolderServices = false });
        sim.SaveRace(new Race(0, "5K", 0, 5000, 1, null, 0));
        var any = Sync(dir2, new Fake((_, _) => Json(HttpStatusCode.OK, "{}")));
        Assert.False((await CentralRaceClient.SendResultsAsync(sim, any, Url)).Ok);
        Assert.Null(sim.CentralRaceUid);
    }

    [Fact]
    public async Task Baglanti_adresi_ve_erisilebilirlik_yalnizca_olculen_durum()
    {
        Assert.Null(CentralRaceClient.PublicLink("", "", 1001));
        Assert.Null(CentralRaceClient.PublicLink(Url, "", null));
        Assert.Equal(Url + "/1001", CentralRaceClient.PublicLink(Url, "", 1001));
        Assert.Equal("https://sonuc.example/1001", CentralRaceClient.PublicLink(Url, "https://sonuc.example/", 1001));

        Assert.Equal(WebLinkState.NotConfigured, await CentralRaceClient.CheckPublicAsync(null));
        var ok = new Fake((_, req) => Json(req.RequestUri!.AbsolutePath == "/api/v1/public/races/1001" ? HttpStatusCode.OK : HttpStatusCode.BadRequest, "{}"));
        Assert.Equal(WebLinkState.Reachable, await CentralRaceClient.CheckPublicAsync("https://sonuc.example/1001", ok));
        Assert.Null(ok.Seen.Single().Body.Length == 0 ? null : "gövde");
        Assert.Equal(WebLinkState.NotPublished, await CentralRaceClient.CheckPublicAsync("https://sonuc.example/1002", new Fake((_, _) => Json(HttpStatusCode.NotFound, "{}"))));
        Assert.Equal(WebLinkState.Unreachable, await CentralRaceClient.CheckPublicAsync("https://sonuc.example/1003", new Fake((_, _) => throw new HttpRequestException("yok"))));
        Assert.Equal(WebLinkState.Unreachable, await CentralRaceClient.CheckPublicAsync("https://sonuc.example/1004", new Fake((_, _) => Json(HttpStatusCode.BadGateway, ""))));

        // gönderim revizyonu her zaman artar (eski gönderim yenisinin üzerine yazılamaz)
        long a = CentralRaceClient.NextRevision("r"), b = CentralRaceClient.NextRevision("r");
        Assert.True(b > a);
    }
}
