using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 100: tek izleme ölçümü (yöntem başına).</summary>
public sealed record ClockMonitorRow(DateTime LocalTime, double Minute, string Method, double? DriftMs, double? UncertaintyMs, ClockVerdict? Verdict,
    int Queries, double? RoundTripMs, string Error);

/// <summary>
/// Revizyon 100: GERÇEK reader için SALT OKUNUR uzun süreli saat izleme (donanım karşılaştırma testi; reader saati DEĞİŞTİRİLMEZ):
/// <c>YBT.exe --ipico-izle &lt;ip&gt; &lt;klasör&gt; [dakika]</c>. Her 30 sn'de aynı kontrol bağlantısında iki yöntemle ölçer — IP-X Get-Date
/// (IPICO Dashboard yöntemi, saniyenin yüzde biri) ve metin getdate (saniye geçişi) — ve NTP referansına göre farkı, belirsizliği ve kararı
/// (EŞİT / EŞİT DEĞİL / SINIRDA; tolerans 500 ms, ARTIRILMAZ) yazar. NTP 5 dk'da bir hassas yenilenir; ölçüm ile NTP aynı tekdüze zaman
/// çizgisinde karşılaştırılır (<see cref="ReferenceTimeline"/>). Çıktı <c>saat-izleme.csv</c> + <c>saat-izleme-ozet.txt</c>.
/// Gönderilen komutlar YALNIZCA help, getdate ve ab00000222. Aynı anda YBT / Dashboard reader'ın 9999 portuna bağlıysa ölçüm reddedilir
/// (yanıtlar bütün bağlantılara yazılır) ve başarısız sayılır.
/// </summary>
public static class ReaderClockMonitor
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(500);

    /// <summary>Karar (ortak kural <see cref="ReaderClockMath.VerdictOf"/> ile aynı eşikler).</summary>
    public static ClockVerdict VerdictOf(TimeSpan drift, TimeSpan uncertainty, TimeSpan tolerance) =>
        drift.Duration() + uncertainty <= tolerance ? ClockVerdict.Equal
        : drift.Duration() - uncertainty > tolerance ? ClockVerdict.NotEqual
        : ClockVerdict.Borderline;

    public static async Task<string> RunAsync(string host, string outDir, int minutes, CancellationToken ct = default, int port = IpicoControlProtocol.DefaultPort)
    {
        Directory.CreateDirectory(outDir);
        string csv = Path.Combine(outDir, "saat-izleme.csv");
        File.WriteAllText(csv, "zaman;dakika;yontem;fark_ms;belirsizlik_ms;karar;sorgu;gidis_donus_ms;hata\r\n", new UTF8Encoding(true));
        var rows = new List<ClockMonitorRow>();
        var target = IPAddress.Parse(host);
        var same = LocalRoute.SameSubnet(LocalRoute.Current(), target);
        var local = same.FirstOrDefault()?.Address;
        var reference = new ReferenceClock(new SntpTimeSource(), ReferenceClock.DefaultServers);
        var zone = ReaderClockMath.TurkeyZone();
        var started = DateTime.Now;
        var sw = Stopwatch.StartNew();
        long nextNtp = 0;
        IpicoControlClient? client = null;
        void Add(ClockMonitorRow r)
        {
            rows.Add(r);
            string F(double? v) => v is { } x ? x.ToString("0.0", CultureInfo.InvariantCulture) : "";
            File.AppendAllText(csv, string.Join(";", r.LocalTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                r.Minute.ToString("0.00", CultureInfo.InvariantCulture), r.Method, F(r.DriftMs), F(r.UncertaintyMs), r.Verdict?.ToString() ?? "",
                r.Queries.ToString(CultureInfo.InvariantCulture), F(r.RoundTripMs), r.Error.Replace(";", ",").Replace("\r", " ").Replace("\n", " ")) + "\r\n", Encoding.UTF8);
        }
        try
        {
            while (sw.Elapsed < TimeSpan.FromMinutes(minutes))
            {
                long tick = sw.ElapsedMilliseconds;
                double minute = sw.Elapsed.TotalMinutes;
                if (tick >= nextNtp)
                {
                    bool ok = await reference.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
                    nextNtp = tick + (long)(ok ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(30)).TotalMilliseconds;
                }
                foreach (bool ipx in new[] { true, false })
                {
                    string method = ipx ? "IP-X (Dashboard)" : "getdate";
                    try
                    {
                        if (client is null || !client.IsAlive)
                        {
                            if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
                            client = await IpicoControlClient.ConnectAsync(host, port, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                            await client.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
                            await client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                        }
                        Add(await ProbeAsync(client, ipx, reference, zone, minute, ct).ConfigureAwait(false));
                    }
                    catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or NotSupportedException or System.Net.Sockets.SocketException)
                    {
                        Add(new ClockMonitorRow(DateTime.Now, minute, method, null, null, null, 0, null, ex.Message));
                        if (ex is not NotSupportedException && client is not null)
                        {
                            await client.DisposeAsync().ConfigureAwait(false);
                            client = null;
                        }
                    }
                }
                var wait = TimeSpan.FromMilliseconds(tick) + Interval - sw.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
        }
        string summary = Summarize(rows, host, started, minutes);
        File.WriteAllText(Path.Combine(outDir, "saat-izleme-ozet.txt"), summary, new UTF8Encoding(true));
        return summary;
    }

    /// <summary>
    /// Tek salt okunur ölçüm (getdate ya da IP-X; reader saati DEĞİŞMEZ): reader − NTP farkı, belirsizlik ve ortak karar. Ölçüm ile NTP aynı tekdüze
    /// zaman çizgisinde karşılaştırılır (Windows saatindeki adım / sapma farka karışmaz). Revizyon 103: kararlılık izlemesi de bunu kullanır.
    /// </summary>
    public static async Task<ClockMonitorRow> ProbeAsync(IpicoControlClient client, bool ipx, ReferenceClock reference, TimeZoneInfo zone, double minute, CancellationToken ct)
    {
        string method = ipx ? "IP-X (Dashboard)" : "getdate";
        var p = new ReaderClockProbeSession(client, ipx);
        await p.TransitionAsync(null, TimeSpan.FromMilliseconds(45), ct).ConfigureAwait(false);
        if (reference.Current is not { } r)
        {
            return new ClockMonitorRow(DateTime.Now, minute, method, null, null, ClockVerdict.Unverified, p.Samples.Count, p.MinRoundTrip.TotalMilliseconds,
                "NTP referansı doğrulanmadı: " + reference.StatusText);
        }
        var tl = ReferenceTimeline.TimelineMinusReference(r, client.BaseUtc, client.BaseTimestamp);
        var (z, drift) = ReaderClockSynchronizer.Split(p.Mid, tl, zone.GetUtcOffset(DateTime.UtcNow));
        var unc = p.HalfWidth + r.Uncertainty + ReferenceTimeline.AgeUncertainty(r, Stopwatch.GetTimestamp(), DateTime.UtcNow);
        var verdict = z != TimeSpan.Zero ? ClockVerdict.NotEqual : VerdictOf(drift, unc, Tolerance);
        return new ClockMonitorRow(DateTime.Now, minute, method, drift.TotalMilliseconds, unc.TotalMilliseconds, verdict, p.Samples.Count,
            p.MinRoundTrip.TotalMilliseconds, z != TimeSpan.Zero ? "saat dilimi farkı " + ReaderClockMath.ZoneText(z) : "");
    }

    /// <summary>Özet: 0 / 5 / 15 / 30 / 60. dakika farkları, sapma eğimi, kendiliğinden karar değişimleri, başarısız sorgular (test edilir).</summary>
    public static string Summarize(IReadOnlyList<ClockMonitorRow> rows, string host, DateTime started, int minutes)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"YBT Revizyon 100 — reader saat izleme (SALT OKUNUR) — reader {host}, başlangıç {started:dd.MM.yyyy HH:mm:ss}, süre {minutes} dk, aralık {Interval.TotalSeconds:0} sn.");
        sb.AppendLine($"Tolerans ±{Tolerance.TotalMilliseconds:0} ms (artırılmadı). Fark = reader − NTP (Türkiye saati). Belirsizlik = reader ölçümü + NTP + NTP yaşı.");
        foreach (var g in rows.GroupBy(r => r.Method))
        {
            var ok = g.Where(r => r.DriftMs is not null).ToList();
            sb.AppendLine();
            sb.AppendLine($"[{g.Key}] ölçüm {g.Count()}, başarılı {ok.Count}, başarısız {g.Count(r => r.DriftMs is null)}");
            if (ok.Count == 0)
            {
                foreach (var e in g.Select(r => r.Error).Where(e => e.Length > 0).Distinct().Take(3)) sb.AppendLine("  hata: " + e);
                continue;
            }
            foreach (int m in new[] { 0, 5, 15, 30, 60 })
            {
                if (m > minutes) break;
                var near = ok.MinBy(r => Math.Abs(r.Minute - m))!;
                if (Math.Abs(near.Minute - m) > 1.5) continue;
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {m,2}. dk: fark {near.DriftMs:+0.0;-0.0} ms ±{near.UncertaintyMs:0.0} ms → {near.Verdict}"));
            }
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  belirsizlik ort ±{ok.Average(r => r.UncertaintyMs!.Value):0.0} ms (en dar ±{ok.Min(r => r.UncertaintyMs!.Value):0.0}, en geniş ±{ok.Max(r => r.UncertaintyMs!.Value):0.0}); " +
                $"ardışık ölçüm farkı ort {Jitter(ok):0.0} ms; sorgu ort {ok.Average(r => r.Queries):0.0}; gidiş-dönüş ort {ok.Average(r => r.RoundTripMs ?? 0):0.0} ms"));
            if (Slope(ok) is { } slope) sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  sapma eğimi {slope:+0.0;-0.0} ms/saat"));
            int changes = 0, reds = 0;
            ClockVerdict? prev = null;
            foreach (var r in ok)
            {
                if (prev is { } p && p != r.Verdict) changes++;
                if (prev is ClockVerdict.Equal && r.Verdict is not ClockVerdict.Equal) reds++;
                prev = r.Verdict;
            }
            sb.AppendLine($"  karar dağılımı: {string.Join(", ", ok.GroupBy(r => r.Verdict).Select(v => $"{v.Key} {v.Count()}"))}; karar değişimi {changes}, EŞİT'ten kendiliğinden çıkış {reds}");
        }
        sb.AppendLine();
        sb.AppendLine("Not: Bu araç bip sesini ölçemez; bip kulakla gözlenip test formuna yazılmalıdır.");
        return sb.ToString();
    }

    private static double Jitter(List<ClockMonitorRow> ok) =>
        ok.Count < 2 ? 0 : ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b.DriftMs!.Value - a.DriftMs!.Value)).Average();

    private static double? Slope(List<ClockMonitorRow> ok)
    {
        if (ok.Count < 3 || ok[^1].Minute - ok[0].Minute < 5) return null;
        double mx = ok.Average(r => r.Minute), my = ok.Average(r => r.DriftMs!.Value);
        double num = ok.Sum(r => (r.Minute - mx) * (r.DriftMs!.Value - my)), den = ok.Sum(r => (r.Minute - mx) * (r.Minute - mx));
        return den == 0 ? null : num / den * 60;
    }
}
