using System.Net;
using System.Text.Json;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 92: merkezden alınan saha (Agent) okumalarının ana YBT.exe'de işlenmesi. SENTETİK yarış; gerçek reader / sunucu DEĞİL.
/// Denetlenen: okumanın alındığı kontrol noktasına ve merkezi reader kaydına yazılması, ara derecenin resmi starttan (Gun) hesaplanması,
/// mükerrer olmaması, başka yarış / yanlış nokta okumasının işlenmemesi, imlecin kalıcılığı, simülasyonun ayrı tutulması.
/// </summary>
public sealed class Revizyon92SahaOkumaTests
{
    private const string Pc1 = "11111111-1111-1111-1111-111111111111";
    private const string R1 = "aaaaaaaa-0000-0000-0000-000000000001", R2 = "aaaaaaaa-0000-0000-0000-000000000002", R9 = "aaaaaaaa-0000-0000-0000-000000000009";
    private const string Url = "http://127.0.0.1:8089";
    private static readonly DateTime Gun = new(2026, 12, 20, 9, 0, 0);

    private static DeviceInventory Inventory() => DeviceInventory.CreateDefault().WithCentral(CentralInventorySync.Parse(JsonSerializer.Serialize(new
    {
        schema = 1, revision = 1, generatedUtc = "2026-12-11T10:00:00Z", contentSha256 = "x",
        computers = new[] { new { deviceUid = Pc1, name = "SPOR-COM1", address = "", enabled = true, description = "" } },
        readers = new[] { (R1, "Reader01", "10.0.0.1"), (R2, "Reader02", "10.0.0.2") }
            .Select(r => new { deviceUid = r.Item1, name = r.Item2, ip = r.Item3, tcpPort = 10000, computerUid = Pc1, connectionMethod = "field_computer", enabled = true, description = "" }),
    }), Url, null));

    private static (EventRuntime Rt, TimingPoint P4, Athlete A, int RaceId) Ready(TempDir dir)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "Sentetik 92", DataClass.Real, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        rt.SaveRaceInfo("Sentetik 92", new DateTime(2026, 12, 20), "Test");
        rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 1200));
        var main = rt.MainFinish!;
        var race = rt.Engine.Races.Single(r => r.Name == "10K");
        rt.SaveCourse(race.Id, [new CourseEditItem(0, "4K", PointKind.Checkpoint, 4000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        rt.SetSharedStartFinish(race.Id, true);
        var p4 = rt.Engine.Points.Single(p => p.Name == "4K");
        rt.Inventory = Inventory();
        rt.AssignInventoryDevices(p4.Id, rt.Inventory.Computer(DeviceInventory.CentralPrefix + Pc1), [.. rt.Inventory.ReadersFor(DeviceInventory.CentralPrefix + Pc1)]);
        var a = rt.SaveAthlete(new Athlete(0, "101", "058000000101", "Test", "Sporcu", race.Id, "TUR", "", "E", "30-34", null));
        rt.SaveRace(rt.Engine.Races.Single(r => r.Id == race.Id) with { GunTime = Gun });   // resmi Gun Start
        Assert.NotNull(rt.BuildCentralPublish().Uid);   // merkezi yarış kimliği
        return (rt, p4, a, race.Id);
    }

    private static CentralReadItem Item(long seq, string point, string reader, string chip, DateTime time, string name = "Reader01") =>
        new(seq, point, reader, name, "SPOR-COM1", chip, time.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture),
            IpicoLineBuilder.BuildTagLine(0, chip, 1, 1, time));

    private static TimeSpan? Split(EventRuntime rt, int raceId, int athleteId, int pointId)
    {
        var slots = rt.Engine.GetCourseSlots(raceId);
        int i = slots.ToList().FindIndex(s => s.Point.Id == pointId && s.Role == PointKind.Checkpoint);
        return rt.Engine.GetResult(athleteId)!.CourseSplits![i];
    }

    [Fact]
    public async Task Saha_okumasi_dogru_noktaya_islenir_ara_derece_resmi_starttan_mukerrer_olmaz()
    {
        using var dir = new TempDir();
        var (rt, p4, a, raceId) = Ready(dir);
        await using (rt)
        {
            string uid = rt.CentralRaceUid!;
            string point = $"{uid}/p{p4.Id}";
            Assert.Equal(0, rt.CentralReadsCursor);
            var t = Gun + new TimeSpan(0, 0, 20, 15, 250);

            var r = rt.ApplyCentralReads([Item(1, point, R1, "058000000101", t)], 1);
            Assert.Equal(1, r.Added);
            Assert.Equal(0, r.NewReaders);   // yarıştaki merkezi reader kaydı kullanıldı
            Assert.Equal(new TimeSpan(0, 0, 20, 15, 250), Split(rt, raceId, a.Id, p4.Id));   // 4K derecesi = reader zamanı − resmi Gun Start (milisaniye korunur)
            Assert.Equal(1, rt.CentralReadsCursor);
            var reader1 = rt.Readers.Single(x => x.Config.DeviceId == DeviceInventory.CentralPrefix + R1).Config;
            Assert.Contains(IpicoLineBuilder.BuildTagLine(0, "058000000101", 1, 1, t), rt.Db.GetTagLinesForReader(reader1.Id));   // ham satır değişmeden

            // Aynı okuma yeniden geldi (Agent yeniden gönderdi / imleç geri alındı): çoğalmaz.
            var again = rt.ApplyCentralReads([Item(1, point, R1, "058000000101", t)], 1);
            Assert.Equal((0, 1), (again.Added, again.Duplicates));

            // Yarışta kaydı olmayan merkezi reader: okumanın noktasında bağlanılmayan kayıt açılır, okuma kaybolmaz.
            var t2 = t.AddSeconds(5);
            var r9 = rt.ApplyCentralReads([Item(2, point, R9, "058000000777", t2, "Reader09")], 2);
            Assert.Equal((1, 1, 1), (r9.Added, r9.NewReaders, r9.UnknownChip));
            var created = rt.Readers.Single(x => x.Config.DeviceId == DeviceInventory.CentralPrefix + R9).Config;
            Assert.Equal(p4.Id, created.PointId);
            Assert.False(created.Enabled);
            Assert.Equal("", created.Host);   // sahte IP üretilmez

            // Başka yarışın okuması ve yarışta başka noktadaki reader'dan gelen okuma işlenmez.
            var other = rt.ApplyCentralReads([Item(3, "ffffffff-0000-0000-0000-000000000000/p1", R1, "058000000101", t.AddMinutes(1))], 3);
            Assert.Equal((0, 1), (other.Added, other.OtherRace));
            var wrong = rt.ApplyCentralReads([Item(4, $"{uid}/p{rt.MainFinish!.Id}", R1, "058000000101", t.AddMinutes(2))], 4);
            Assert.Equal(0, wrong.Added);
            Assert.NotEmpty(wrong.Problems);
            Assert.Equal(new TimeSpan(0, 0, 20, 15, 250), Split(rt, raceId, a.Id, p4.Id));   // derece değişmedi
            Assert.Equal(4, rt.CentralReadsCursor);
        }
        // İmleç ve okumalar kalıcı (yeniden açılış).
        await using (var reopened = EventRuntime.Open(dir.File(RaceFolder.DbFileName), new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false }))
        {
            Assert.Equal(4, reopened.CentralReadsCursor);
            var race = reopened.Engine.Races.Single(r => r.Name == "10K");
            var athlete = reopened.Engine.Athletes.Single(x => x.Bib == "101");
            Assert.Equal(new TimeSpan(0, 0, 20, 15, 250), Split(reopened, race.Id, athlete.Id, reopened.Engine.Points.Single(p => p.Name == "4K").Id));
        }
    }

    private sealed class Fake(Func<string, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        public List<(string Path, string Key)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter ?? ""));
            var (code, text) = respond(request.RequestUri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Pass(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(inner, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => _invoker.SendAsync(request, ct);
    }

    [Fact]
    public async Task Merkezden_alma_imlecle_sayfalar_yaris_anahtariyla_ister_bozuk_yaniti_kullanmaz()
    {
        using var dir = new TempDir();
        const string uid = "c0ffee00-0000-4000-8000-000000000092";
        string body = JsonSerializer.Serialize(new
        {
            raceUid = uid, last = 7L, more = true,
            reads = new[] { new { seq = 6L, pointUid = uid + "/p2", readerUid = R1, readerName = "Reader01", computerName = "SPOR-COM1", chip = "058000000101", readerTime = "2026-12-20 09:20:15.250", rawLine = "x" },
                            new { seq = 7L, pointUid = uid + "/p2", readerUid = R1, readerName = "Reader01", computerName = "SPOR-COM1", chip = "058000000102", readerTime = "2026-12-20 09:20:16.000", rawLine = "y" } },
        });
        var fake = new Fake(path => path.Contains("after=5", StringComparison.Ordinal) ? (HttpStatusCode.OK, body)
            : path.Contains("after=9", StringComparison.Ordinal) ? (HttpStatusCode.OK, body.Replace("\"seq\":6", "\"seq\":3", StringComparison.Ordinal))   // geri giden sıra
            : (HttpStatusCode.NotFound, "{\"error\":\"yok\"}"));
        var sync = new CentralInventorySync(dir.Path, null, () => new Pass(fake));
        sync.Secrets.Save(CentralCredentials.ManagementSlot(Url), "ybt_yonetim_0123456789abcdef");

        var page = await CentralRaceClient.FieldReadsAsync(sync, Url, uid, 5);
        Assert.True(page.Ok, page.Problem);
        Assert.Equal((2, 7L, true), (page.Reads.Count, page.Last, page.More));
        Assert.Equal("2026-12-20 09:20:15.250", page.Reads[0].ReaderTime);
        Assert.Contains($"/api/v1/races/{uid}/reads?after=5&limit=2000", fake.Seen[0].Path, StringComparison.Ordinal);
        Assert.Equal("ybt_yonetim_0123456789abcdef", fake.Seen[0].Key);

        var bad = await CentralRaceClient.FieldReadsAsync(sync, Url, uid, 9);
        Assert.False(bad.Ok);
        Assert.Equal(9, bad.Last);   // imleç geri gitmez
        var old = await CentralRaceClient.FieldReadsAsync(sync, Url, uid, 0);
        Assert.False(old.Ok);
        Assert.Contains("HTTP 404", old.Problem, StringComparison.Ordinal);   // eski sunucu sürümü açıkça bildirilir
        Assert.False((await CentralRaceClient.FieldReadsAsync(new CentralInventorySync(dir.File("bos"), null, () => new Pass(fake)), Url, uid, 0)).Ok);   // kimlik yok
    }

    [Fact]
    public async Task Simulasyon_yarisina_saha_okumasi_islenmez()
    {
        using var dir = new TempDir();
        await using var sim = EventRuntime.CreateNew(dir.File("sim.db"), "Sim", DataClass.Sim, new AppLog(dir.File("log")), new RuntimeOptions { FolderServices = false });
        Assert.Throws<InvalidOperationException>(() => sim.ApplyCentralReads([], 1));
    }
}
