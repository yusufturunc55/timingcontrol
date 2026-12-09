using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 65: Revizyon 63 – 64 sürümlerindeki eşitleme algoritmasının AYNI kopyası — YALNIZCA gerçek cihaz karşılaştırma testi için
/// (<see cref="ReaderClockBenchmark"/>). Uygulama bu kodu kullanmaz. Yalnızca help / getdate / setdate gönderir.
/// </summary>
public static class LegacyReaderClockSync
{
    public static readonly TimeSpan TargetHalfWidth = TimeSpan.FromMilliseconds(5);
    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(3);
    public const int MaxRefineRounds = 6;

    public static async Task<(long Lo, long Hi, IReadOnlyList<IpicoDateSample> Samples)> MeasureAsync(IpicoControlClient client, CancellationToken ct, int maxQueries = 90)
    {
        var samples = new List<IpicoDateSample>();
        (long Lo, long Hi)? b = null;
        while (samples.Count < 70)
        {
            samples.Add(await client.GetDateAsync(ReplyTimeout, ct).ConfigureAwait(false));
            b = ReaderClockInterval.Bounds(samples) ?? throw new InvalidDataException("Reader saat yanıtları tutarsız; ölçüm reddedildi.");
            if (b.Value.Hi - b.Value.Lo < ReaderClockInterval.Second.Ticks * 9 / 10 && samples.Count >= 4) break;
            await Task.Delay(20, ct).ConfigureAwait(false);
        }
        var rtt = samples.Min(s => s.RoundTrip);
        int round = 0;
        while (samples.Count < maxQueries && round < MaxRefineRounds && b is { } cur && (cur.Hi - cur.Lo) / 2 > TargetHalfWidth.Ticks)
        {
            long mid = (cur.Lo + cur.Hi) / 2;
            long quarter = Math.Max((cur.Hi - cur.Lo) / 4, TimeSpan.TicksPerMillisecond);
            long shift = (round % 2 == 0 ? -quarter : quarter);
            DateTime now = client.NowUtc();
            DateTime readerNow = now.AddTicks(mid);
            DateTime edge = new DateTime(readerNow.Ticks - readerNow.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified).AddSeconds(1);
            DateTime sendAt = DateTime.SpecifyKind(edge, DateTimeKind.Utc).AddTicks(-mid + shift - rtt.Ticks / 2);
            while (sendAt - now < TimeSpan.FromMilliseconds(30)) { sendAt = sendAt.AddSeconds(1); }
            await ReaderClockProbe.WaitUntilAsync(client, sendAt, ct).ConfigureAwait(false);
            samples.Add(await client.GetDateAsync(ReplyTimeout, ct).ConfigureAwait(false));
            b = ReaderClockInterval.Bounds(samples) ?? throw new InvalidDataException("Reader saat yanıtları tutarsız; ölçüm reddedildi.");
            rtt = samples.Min(s => s.RoundTrip);
            round++;
        }
        return (b!.Value.Lo, b.Value.Hi, samples);
    }

    /// <summary>Revizyon 63 akışı: yeni bağlantı, 300 ms bekleme, help, ölçüm, 600 ms ileri saniye + RTT/2, 300 ms bekleme, yeniden ölçüm (en çok 2 deneme).</summary>
    public static async Task<BenchmarkRun> SyncAsync(string host, int port, IPAddress? local, ReferenceSample reference, TimeSpan referenceZone, TimeSpan tolerance,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        int queries = 0, sets = 0;
        await using var client = await IpicoControlClient.ConnectAsync(host, port, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
        await client.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
        string help = await client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        if (!IpicoControlProtocol.HelpListsDateCommands(help)) return BenchmarkRun.Failed("eski", "help setdate listelemiyor", sw.Elapsed);
        var (lo0, hi0, s0) = await MeasureAsync(client, ct).ConfigureAwait(false);
        queries += s0.Count;
        TimeSpan pcOffset = reference.PcOffset;
        TimeSpan refUnc = reference.Uncertainty;
        var (zone, drift0) = ReaderClockMath.SplitZone(TimeSpan.FromTicks((lo0 + hi0) / 2) + pcOffset - referenceZone);
        TimeSpan targetShift = -pcOffset + referenceZone + zone;
        TimeSpan correction = TimeSpan.Zero;
        TimeSpan rtt = s0.Min(x => x.RoundTrip);
        TimeSpan drift1 = drift0, half1 = TimeSpan.FromTicks((hi0 - lo0) / 2);
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            DateTime now = client.NowUtc();
            DateTime targetLocal = now + TimeSpan.FromMilliseconds(600) + targetShift;
            DateTime s = new DateTime(targetLocal.Ticks - targetLocal.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified).AddSeconds(1);
            DateTime sendAt = DateTime.SpecifyKind(s, DateTimeKind.Utc) - targetShift - TimeSpan.FromTicks(rtt.Ticks / 2) + correction;
            await ReaderClockProbe.WaitUntilAsync(client, sendAt, ct).ConfigureAwait(false);
            await client.SetDateAsync(s, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            sets++;
            await Task.Delay(300, ct).ConfigureAwait(false);
            var (lo1, hi1, s1) = await MeasureAsync(client, ct).ConfigureAwait(false);
            queries += s1.Count;
            rtt = s1.Min(x => x.RoundTrip);
            var (zone1, d1) = ReaderClockMath.SplitZone(TimeSpan.FromTicks((lo1 + hi1) / 2) + pcOffset - referenceZone);
            drift1 = zone1 == zone ? d1 : d1 + zone1 - zone;
            half1 = TimeSpan.FromTicks((hi1 - lo1) / 2);
            if (drift1.Duration() + half1 + refUnc <= tolerance) break;
            correction += drift1;
        }
        bool ok = drift1.Duration() + half1 + refUnc <= tolerance;
        return new BenchmarkRun("eski", ok, ok ? null : "tolerans dışı", sw.Elapsed, drift0, drift1, half1 + refUnc, queries + sets, sets, true);
    }
}

/// <summary>Bir eşitleme denemesinin ölçülen sonucu (karşılaştırma raporu).</summary>
public sealed record BenchmarkRun(string Algorithm, bool Ok, string? Error, TimeSpan Duration, TimeSpan? DriftBefore, TimeSpan? DriftAfter, TimeSpan? Uncertainty,
    int Queries, int SetDates, bool Changed)
{
    /// <summary>Eşitlemeden sonra BAĞIMSIZ hassas ölçümle bulunan fark (algoritmanın kendi bildirdiği değil).</summary>
    public TimeSpan? VerifiedDrift { get; init; }
    public TimeSpan? VerifiedHalfWidth { get; init; }
    public TimeSpan? VerifiedReferenceUncertainty { get; init; }
    public TimeSpan? Desync { get; init; }

    public static BenchmarkRun Failed(string algorithm, string error, TimeSpan duration) => new(algorithm, false, error, duration, null, null, null, 0, 0, false);
}

/// <summary>
/// Revizyon 65: GERÇEK reader üzerinde eski ve yeni eşitleme algoritmasının karşılaştırması (yalnızca kullanıcı onayıyla, aktif yarış yokken
/// elle başlatılır: <c>YBT.exe --ipico-esitle-karsilastir &lt;ip&gt; &lt;klasör&gt; [adet]</c>). Her denemeden önce reader saati bilerek
/// 1–3 sn kaydırılır (setdate), sonra algoritma çalışır, ardından BAĞIMSIZ hassas ölçümle (saniye geçişi + 3 ince ayar, taze NTP) gerçek fark
/// bulunur. Eski / yeni sırayla dönüşümlü çalışır. Sonuç olduğu gibi (seçilmeden, yuvarlanmadan) yazılır. Son işlem yeni algoritmayla eşitlemedir.
/// Ham chip verisi yoktur (geçici yarış klasörü); reader hafızasına dokunulmaz; reader yeniden başlatılmaz.
/// </summary>
public static class ReaderClockBenchmark
{
    /// <summary>
    /// Revizyon 65: SALT OKUNUR ölçüm karşılaştırması (yalnızca help / getdate; reader saati DEĞİŞMEZ): eski ölçüm (yeni bağlantı + 300 ms bekleme +
    /// help + en çok 6 ince ayar) ile yeni ölçüm (açık bağlantı + önbellekli help + beklentiye zamanlı saniye geçişi; isteğe göre 0–2 ince ayar).
    /// Rapor olcum-karsilastirma.txt; bütün denemeler yazılır.
    /// </summary>
    public static async Task<string> RunMeasureOnlyAsync(string host, string outDir, int count, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        void L(string s)
        {
            sb.AppendLine(s);
            File.WriteAllText(Path.Combine(outDir, "olcum-karsilastirma.txt"), sb.ToString(), Encoding.UTF8);
        }
        Directory.CreateDirectory(outDir);
        L($"IPICO SALT OKUNUR ölçüm karşılaştırması — {DateTime.Now:dd.MM.yyyy HH:mm:ss}; reader {host}:{IpicoControlProtocol.DefaultPort}; her yöntem {count} deneme.");
        L("Gönderilen komutlar YALNIZCA help ve getdate. Reader saati değiştirilmez.");
        var target = IPAddress.Parse(host);
        var same = LocalRoute.SameSubnet(LocalRoute.Current(), target);
        var local = same.FirstOrDefault()?.Address;
        L("Yerel arayüz: " + ReaderClockProbe.Describe(local, same));
        var rows = new List<(string Method, double Ms, int Queries, double Half, double Mid)>();
        IpicoControlClient? warm = null;
        TimeSpan? prior = null;
        TimeSpan rttHint = TimeSpan.FromMilliseconds(60);
        try
        {
            for (int i = 0; i < count * 4; i++)
            {
                string method = (i % 4) switch { 0 => "eski", 1 => "yeni (0 ince ayar)", 2 => "yeni (1 ince ayar)", _ => "yeni (2 ince ayar)" };
                var sw = Stopwatch.StartNew();
                try
                {
                    if (i % 4 == 0)
                    {
                        if (warm is not null)
                        {
                            await warm.DisposeAsync().ConfigureAwait(false);   // aynı anda iki bağlantı açık kalmasın (yanıtlar bütün bağlantılara yazılır)
                            warm = null;
                        }
                        await using var c = await IpicoControlClient.ConnectAsync(host, IpicoControlProtocol.DefaultPort, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                        await c.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
                        await c.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                        var (lo, hi, samples) = await LegacyReaderClockSync.MeasureAsync(c, ct).ConfigureAwait(false);
                        sw.Stop();
                        rows.Add((method, sw.Elapsed.TotalMilliseconds, samples.Count, (hi - lo) / 2.0 / TimeSpan.TicksPerMillisecond, (lo + hi) / 2.0 / TimeSpan.TicksPerMillisecond));
                    }
                    else
                    {
                        warm ??= await IpicoControlClient.ConnectAsync(host, IpicoControlProtocol.DefaultPort, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                        var p = new ReaderClockProbeSession(warm);
                        (long, long)? pr = prior is { } x ? (x.Ticks - TimeSpan.FromMilliseconds(80).Ticks, x.Ticks + TimeSpan.FromMilliseconds(80).Ticks) : null;
                        await p.TransitionAsync(pr, rttHint, ct).ConfigureAwait(false);
                        for (int k = 0; k < i % 4 - 1; k++) await p.RefineAsync(ct).ConfigureAwait(false);
                        sw.Stop();
                        prior = p.Mid;
                        rttHint = p.MinRoundTrip;
                        var b = p.Bounds!.Value;
                        rows.Add((method, sw.Elapsed.TotalMilliseconds, p.Samples.Count, (b.Hi - b.Lo) / 2.0 / TimeSpan.TicksPerMillisecond, (b.Lo + b.Hi) / 2.0 / TimeSpan.TicksPerMillisecond));
                    }
                    var r = rows[^1];
                    L($"{i + 1,2} | {method} | {r.Ms:0} ms | {r.Queries} sorgu | ±{r.Half:0.0} ms | reader − bilgisayar UTC (orta) {r.Mid:0.0} ms");
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or System.Net.Sockets.SocketException)
                {
                    L($"{i + 1,2} | {method} | BAŞARISIZ: {ex.Message}");
                    rows.Add((method + " (başarısız)", sw.Elapsed.TotalMilliseconds, 0, double.NaN, double.NaN));
                }
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (warm is not null) await warm.DisposeAsync().ConfigureAwait(false);
        }
        L("");
        L("ÖZET (bütün denemeler):");
        foreach (var g in rows.GroupBy(r => r.Method))
        {
            var ok = g.Where(r => !double.IsNaN(r.Half)).ToList();
            if (ok.Count == 0)
            {
                L($"{g.Key}: {g.Count()} deneme, hepsi başarısız");
                continue;
            }
            L($"{g.Key}: {g.Count()} deneme; süre ort {ok.Average(r => r.Ms):0} ms (en kısa {ok.Min(r => r.Ms):0}, en uzun {ok.Max(r => r.Ms):0}); sorgu ort {ok.Average(r => r.Queries):0.0}; " +
              $"yarı genişlik ort ±{ok.Average(r => r.Half):0.0} ms (en dar ±{ok.Min(r => r.Half):0.0}, en geniş ±{ok.Max(r => r.Half):0.0}); orta değerlerin yayılımı {ok.Max(r => r.Mid) - ok.Min(r => r.Mid):0.0} ms");
        }
        return sb.ToString();
    }

    public static async Task<string> RunAsync(string host, string outDir, int count, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        void L(string s)
        {
            sb.AppendLine(s);
            File.WriteAllText(Path.Combine(outDir, "karsilastirma.txt"), sb.ToString(), Encoding.UTF8);
        }
        Directory.CreateDirectory(outDir);
        L($"IPICO zaman eşitleme karşılaştırması — {DateTime.Now:dd.MM.yyyy HH:mm:ss}; reader {host}:{IpicoControlProtocol.DefaultPort}; her algoritma {count} deneme.");
        L("Komutlar YALNIZCA: help, getdate, setdate.yymmddHH:MM:SS. Reader hafızası / ayarları / ham chip verisi değişmez; reader yeniden başlatılmaz.");
        var reference = new ReferenceClock(new SntpTimeSource(), ReferenceClock.DefaultServers);
        if (!await reference.RefreshPreciseAsync(4, ct).ConfigureAwait(false))
        {
            L("[HATA] NTP referansı ölçülemedi: " + reference.LastError + " — karşılaştırma yapılmadı.");
            return sb.ToString();
        }
        L("Referans: " + reference.StatusText);
        string folder = Path.Combine(outDir, "gecici-yaris");
        Directory.CreateDirectory(folder);
        var rt = EventRuntime.CreateNew(Path.Combine(folder, RaceFolder.DbFileName), "IPICO karşılaştırma " + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
            DataClass.Real, new AppLog(Path.Combine(outDir, "kayitlar")), new RuntimeOptions { FolderServices = false, AutoReconnect = false });
        try
        {
            rt.ReferenceClock = reference;
            rt.ReferenceZone = TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
            var race = rt.SaveRace(new Race(0, "Test", 0, 1000, 1, null, 60));
            rt.SetSharedStartFinish(race.Id, true);
            var reader = rt.AddDirectReader(host, 10000, rt.MainFinish!.Id, connect: false).Reader;
            var target = IPAddress.Parse(host);
            var local = LocalRoute.SameSubnet(LocalRoute.Current(), target).FirstOrDefault()?.Address;
            L($"Yerel arayüz: {ReaderClockProbe.Describe(local, LocalRoute.SameSubnet(LocalRoute.Current(), target))}");
            var runs = new List<BenchmarkRun>();
            var rnd = new Random();
            L("");
            L("No | Algoritma | Kaydırma | Süre ms | Önce (bildirilen) | Sonra (bildirilen) ± | Sorgu | setdate | BAĞIMSIZ ölçüm sonra ± | Sonuç");
            for (int i = 0; i < count * 2; i++)
            {
                string alg = i % 2 == 0 ? "eski" : "yeni";
                int shiftSec = rnd.Next(1, 4) * (rnd.Next(2) == 0 ? -1 : 1);
                TimeSpan desync;
                try
                {
                    desync = await DesyncAsync(rt, reader.Config.Id, shiftSec, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException)
                {
                    L($"[HATA] {i + 1}: kaydırma yapılamadı: {ex.Message}");
                    runs.Add(BenchmarkRun.Failed(alg, "kaydırma: " + ex.Message, TimeSpan.Zero));
                    continue;
                }
                BenchmarkRun run;
                try
                {
                    if (alg == "eski")
                    {
                        await rt.CloseControlConnectionsAsync().ConfigureAwait(false);   // eski algoritma her seferinde yeni bağlantı açardı; iki bağlantı aynı anda açık kalmaz
                        await reference.RefreshAsync(ct).ConfigureAwait(false);
                        run = await LegacyReaderClockSync.SyncAsync(host, IpicoControlProtocol.DefaultPort, local, reference.Current!,
                            rt.ReferenceZone.GetUtcOffset(DateTime.UtcNow), rt.ClockTolerance, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        var r = await rt.SyncReaderClockAsync(reader.Config.Id, "karşılaştırma testi", false, ct).ConfigureAwait(false);
                        run = new BenchmarkRun("yeni", r.Done, r.Done ? null : r.Message, r.Duration ?? TimeSpan.Zero, r.DriftBefore, r.DriftAfter, r.UncertaintyAfter,
                            r.Queries, r.SetDates, r.Changed);
                    }
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or System.Net.Sockets.SocketException)
                {
                    run = BenchmarkRun.Failed(alg, ex.Message, TimeSpan.Zero);
                }
                var v = await VerifyAsync(rt, reader.Config.Id, reference, ct).ConfigureAwait(false);
                run = run with { VerifiedDrift = v.Drift, VerifiedHalfWidth = v.Half, VerifiedReferenceUncertainty = v.RefUnc, Desync = desync };
                runs.Add(run);
                L($"{i + 1,2} | {alg} | {Ms(desync)} | {run.Duration.TotalMilliseconds:0} | {Ms(run.DriftBefore)} | {Ms(run.DriftAfter)} ±{Num(run.Uncertainty)} | {run.Queries} | {run.SetDates} | " +
                  $"{Ms(v.Drift)} ±{Num(v.Half)} (+NTP ±{Num(v.RefUnc)}) | {(run.Ok ? "doğrulandı" : "BAŞARISIZ: " + run.Error)}");
            }
            L("");
            L("ÖZET (bütün denemeler; hiçbiri atılmadı / seçilmedi). Süre: algoritmanın kendi süresi (onay penceresi yok). Fark: BAĞIMSIZ ölçüm (reader yerel − NTP Türkiye).");
            foreach (string alg in new[] { "eski", "yeni" })
            {
                var all = runs.Where(r => r.Algorithm == alg).ToList();
                var okRuns = all.Where(r => r.Ok).ToList();
                var verified = all.Where(r => r.VerifiedDrift is not null).ToList();
                L($"{alg.ToUpperInvariant()}: deneme {all.Count}, başarısız {all.Count - okRuns.Count}");
                if (okRuns.Count > 0)
                {
                    L($"  süre ms: ortalama {okRuns.Average(r => r.Duration.TotalMilliseconds):0}, en kısa {okRuns.Min(r => r.Duration.TotalMilliseconds):0}, en uzun {okRuns.Max(r => r.Duration.TotalMilliseconds):0}");
                    L($"  sorgu: ortalama {okRuns.Average(r => r.Queries):0.0}; setdate ortalama {okRuns.Average(r => r.SetDates):0.0}");
                    L($"  algoritmanın bildirdiği belirsizlik: ortalama ±{okRuns.Average(r => r.Uncertainty?.TotalMilliseconds ?? 0):0} ms");
                }
                if (verified.Count > 0)
                {
                    L($"  BAĞIMSIZ ölçüm |fark|: ortalama {verified.Average(r => r.VerifiedDrift!.Value.Duration().TotalMilliseconds):0.0} ms, en büyük {verified.Max(r => r.VerifiedDrift!.Value.Duration().TotalMilliseconds):0} ms; " +
                      $"bağımsız ölçüm yarı genişliği ortalama ±{verified.Average(r => r.VerifiedHalfWidth!.Value.TotalMilliseconds):0} ms, NTP ±{verified.Average(r => r.VerifiedReferenceUncertainty!.Value.TotalMilliseconds):0} ms");
                }
            }
            // Son durum: reader yeni algoritmayla eşitlenmiş kalır.
            var final = await rt.SyncReaderClockAsync(reader.Config.Id, "karşılaştırma testi (son)", false, ct).ConfigureAwait(false);
            L("");
            L("Son eşitleme (yeni algoritma): " + final.Message.Replace('\n', ' '));
            return sb.ToString();
        }
        finally
        {
            await rt.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Reader saatini bilerek kaydırır: referans + <paramref name="seconds"/> sn'ye en yakın tam saniye, HİZALANMADAN (salise rastgele).</summary>
    private static async Task<TimeSpan> DesyncAsync(EventRuntime rt, int readerId, int seconds, CancellationToken ct)
    {
        return await rt.RunOnControlConnectionAsync(readerId, async client =>
        {
            var reference = rt.ReferenceClock!.Current!;
            var refLocal = client.NowUtc() - ReferenceTimeline.TimelineMinusReference(reference, client.BaseUtc, client.BaseTimestamp) + rt.ReferenceZone.GetUtcOffset(DateTime.UtcNow);
            var s = new DateTime(refLocal.Ticks - refLocal.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified).AddSeconds(seconds);
            await client.SetDateAsync(s, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            return s - refLocal;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Bağımsız hassas ölçüm: taze NTP (4 sorgu) + saniye geçişi + 3 ince ayar. Reader − NTP (Türkiye) sapması.</summary>
    private static async Task<(TimeSpan? Drift, TimeSpan? Half, TimeSpan? RefUnc)> VerifyAsync(EventRuntime rt, int readerId, ReferenceClock reference, CancellationToken ct)
    {
        try
        {
            await reference.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
            return await rt.RunOnControlConnectionAsync<(TimeSpan?, TimeSpan?, TimeSpan?)>(readerId, async client =>
            {
                var p = new ReaderClockProbeSession(client);
                await p.TransitionAsync(null, TimeSpan.FromMilliseconds(45), ct).ConfigureAwait(false);
                for (int k = 0; k < 3; k++) await p.RefineAsync(ct).ConfigureAwait(false);
                var r = reference.Current!;
                var tmr = ReferenceTimeline.TimelineMinusReference(r, client.BaseUtc, client.BaseTimestamp);
                var (_, drift) = ReaderClockSynchronizer.Split(p.Mid, tmr, rt.ReferenceZone.GetUtcOffset(DateTime.UtcNow));
                return (drift, p.HalfWidth, r.Uncertainty);
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException)
        {
            return (null, null, null);
        }
    }

    private static string Ms(TimeSpan? t) => t is { } x ? ReferenceClock.Ms(x) : "—";
    private static string Num(TimeSpan? t) => t is { } x ? x.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms" : "—";
}
