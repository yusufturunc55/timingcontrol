using System.Diagnostics;
using Timing.App;
using Timing.Clock;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 99: ortak saat kararı (YBT.exe ve Agent aynı <see cref="ReaderClockService"/>): EŞİT / EŞİT DEĞİL / SINIRDA / DOĞRULANAMADI ayrımı,
/// karar değişiminin ek ölçümle doğrulanması, başarısız ölçümde eski ölçümle yeşil gösterilmemesi; tolerans DEĞİŞMEZ. Sahte kontrol sunucusu
/// (127.0.0.1) — gerçek donanım testi DEĞİLDİR. Ayrıca YBT.exe canlı anlık görüntüsünün geçiş rolü ve yarış denemesi.
/// </summary>
[Collection(ReaderClockTimingCollection.Name)]
public class Revizyon99SaatKarariTests
{
    private static TimeSpan LocalOffset => TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);

    private sealed class FakeTime : IReferenceTimeSource
    {
        public Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult(new ReferenceSample(server, DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, Stopwatch.GetTimestamp()));
    }

    private static ReaderClockReport Report(double driftMs, double readerHalfWidthMs, bool reference = true, double ntpRttMs = 20)
    {
        var utc = new DateTime(2027, 5, 9, 9, 0, 0, DateTimeKind.Utc);
        var sample = reference ? new ReferenceSample("ntp", utc, TimeSpan.Zero, TimeSpan.FromMilliseconds(ntpRttMs), 1, 0) : null;
        return ReaderClockMath.Compute(TimeSpan.FromMilliseconds(driftMs), 5, sample, "ntp", TimeSpan.FromHours(3), TimeSpan.FromHours(3),
            TimeSpan.FromMilliseconds(500), utc, TimeSpan.FromMilliseconds(readerHalfWidthMs), direct: true);
    }

    [Fact]
    public void Karar_belirsizlikle_esit_esit_degil_sinirda_dogrulanamadi_ayrilir_tolerans_degismez()
    {
        // belirsizlik = NTP gidiş-dönüşünün yarısı (10 ms) + reader aralığının yarısı.
        var equal = Report(300, 40);
        Assert.Equal(ClockVerdict.Equal, equal.Verdict);
        Assert.True(equal.Verified);
        var border = Report(470, 40);        // 470 + 50 > 500 ama 470 − 50 < 500 → karar verilemez
        Assert.Equal(ClockVerdict.Borderline, border.Verdict);
        Assert.False(border.Verified);       // sınırdaki ölçüm YEŞİL değil (gerçek uyuşmazlık gizlenmez)
        Assert.Contains("sınırında", border.Reason, StringComparison.Ordinal);
        var notEqual = Report(-900, 40);
        Assert.Equal(ClockVerdict.NotEqual, notEqual.Verdict);
        Assert.Contains("eşit değil", notEqual.Reason, StringComparison.Ordinal);
        Assert.Equal(ClockVerdict.Unverified, Report(100, 40, reference: false).Verdict);
        Assert.Equal(500, border.Tolerance.TotalMilliseconds);
        // Saat dilimi farkı gerçek uyuşmazlıktır.
        var zone = ReaderClockMath.Compute(TimeSpan.FromHours(1), 5, new ReferenceSample("ntp", DateTime.UtcNow, TimeSpan.Zero, TimeSpan.FromMilliseconds(20), 1, 0), "ntp",
            TimeSpan.FromHours(3), TimeSpan.FromHours(3), TimeSpan.FromMilliseconds(500), DateTime.UtcNow, TimeSpan.FromMilliseconds(10), true);
        Assert.Equal(ClockVerdict.NotEqual, zone.Verdict);
    }

    private static async Task<(EventRuntime Rt, ReaderRuntime Reader)> NewRace(TempDir dir, int controlPort)
    {
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R99 Test", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        rt.SaveRaceInfo("R99 Test", new DateTime(2027, 5, 9), "Test");
        rt.ReferenceZone = TimeZoneInfo.Local;
        rt.IpicoControlPort = controlPort;
        rt.LocalAddresses = () => [];
        var clock = new ReferenceClock(new FakeTime(), ["test.ntp"]);
        Assert.True(await clock.RefreshAsync());
        rt.ReferenceClock = clock;
        var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
        rt.SetSharedStartFinish(race.Id, true);
        var reader = rt.AddDirectReader("127.0.0.1", 10000, rt.MainFinish!.Id, connect: false).Reader;
        return (rt, reader);
    }

    [Fact]
    public async Task Karar_degisimi_ek_olcumle_dogrulanir_basarisiz_olcumde_eski_olcumle_yesil_gosterilmez()
    {
        var server = new FakeIpicoControlServer(LocalOffset + TimeSpan.FromMilliseconds(5));
        bool serverClosed = false;
        using var dir = new TempDir();
        var (rt, reader) = await NewRace(dir, server.Port);
        try
        {
            int id = reader.Config.Id;
            Assert.True((await rt.MeasureReaderClockAsync(id)).Ok);
            Assert.Equal(ClockVerdict.Equal, rt.DecidedClockVerdictOf(id));
            int afterFirst = server.Commands.Count(c => c == "getdate");

            // Aynı karar: ek ölçüm yapılmaz.
            Assert.True((await rt.MeasureReaderClockAsync(id)).Ok);
            int single = server.Commands.Count(c => c == "getdate") - afterFirst;

            // Saat 3 sn kaydı: karar değişimi EK ölçümle doğrulanır, sonra EŞİT DEĞİL.
            await server.ShiftAsync(TimeSpan.FromSeconds(3));
            int before = server.Commands.Count(c => c == "getdate");
            var changed = await rt.MeasureReaderClockAsync(id);
            Assert.True(changed.Ok);
            int used = server.Commands.Count(c => c == "getdate") - before;
            Assert.True(used > single, $"karar değişiminde ek ölçüm yapılmalı (tek ölçüm {single}, şimdi {used} getdate)");
            Assert.Equal(ClockVerdict.NotEqual, rt.DecidedClockVerdictOf(id));
            Assert.Equal(ClockVerdict.NotEqual, rt.ReportFor(rt.DirectClockOf(id)!).Verdict);

            // Reader kontrol portu yanıt vermiyor: yeniden denenir, yine başarısızsa önceki ölçüm GEÇERSİZ (eski ölçümle karar / yeşil yok).
            await server.DisposeAsync();
            serverClosed = true;
            var failed = await rt.MeasureReaderClockAsync(id);
            Assert.False(failed.Ok);
            Assert.Null(rt.DirectClockOf(id));
            Assert.Null(rt.DecidedClockVerdictOf(id));
        }
        finally
        {
            await rt.DisposeAsync();
            if (!serverClosed) await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Canli_goruntu_gecis_rolunu_ve_yaris_denemesini_tasir_ortak_halida_start_finish_ayri()
    {
        using var dir = new TempDir();
        var rt = EventRuntime.CreateNew(dir.File(RaceFolder.DbFileName), "R99 Canlı", DataClass.Real, new AppLog(dir.File("log")),
            new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        try
        {
            var race = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 600));
            rt.SetSharedStartFinish(race.Id, true);
            var body = LiveSnapshotBuilder.Build(rt, "3f2504e0-4f89-41d3-9a0c-0305e82c3399", 1);
            Assert.Equal(1, body.Distances.Single().Attempt);
            var roles = rt.GetCourseRows(race.Id).Select(r => (r.Point.Id, Role: LiveSnapshotBuilder.RoleCode(r.Role))).ToList();
            Assert.Contains(roles, r => r.Role == "start");
            Assert.Contains(roles, r => r.Role == "finish");
            Assert.Equal(roles.Single(r => r.Role == "start").Id, roles.Single(r => r.Role == "finish").Id);   // aynı nokta, iki ayrı rol
        }
        finally
        {
            await rt.DisposeAsync();
        }
    }
}
