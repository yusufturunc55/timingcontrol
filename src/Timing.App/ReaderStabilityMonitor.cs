using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Timing.Protocol;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 103: kararlılık izlemesinde bir olay (bağlantı durumu, kopma, ilk chip, ağ bağdaştırıcısı olayı).</summary>
public sealed record StabilityEvent(DateTime LocalTime, double Minute, string Kind, string Detail);

/// <summary>Revizyon 103: kararlılık izlemesinin ham sonuçları (özet bunlardan üretilir; test edilir).</summary>
public sealed class StabilityRun
{
    public required string Host { get; init; }
    public required int DataPort { get; init; }
    public required int ControlPort { get; init; }
    public required DateTime Started { get; init; }
    public TimeSpan Duration { get; set; }
    public List<StabilityEvent> Events { get; } = [];
    public List<ClockMonitorRow> Clock { get; } = [];
    /// <summary>Saat ölçümü anındaki Windows saati − NTP (ms; NTP yoksa ölçüm yok).</summary>
    public List<(double Minute, double Ms)> WindowsVsNtp { get; } = [];
    public long Lines { get; set; }
    public long TagReads { get; set; }
    public TimeSpan LongestSilence { get; set; }
    public List<string> AdapterEvents { get; } = [];
}

/// <summary>
/// Revizyon 103: GERÇEK reader için SALT OKUNUR uzun süreli (varsayılan 60 dk) bağlantı + zaman kararlılığı tanılaması:
/// <c>YBT.exe --reader-kararlilik &lt;ip&gt; &lt;klasör&gt; [dakika] [veri portu] [kontrol portu]</c>.
/// <list type="bullet">
/// <item>Veri bağlantısı: ortak taşıyıcı (<see cref="TcpLineTransport"/> + <see cref="ReaderSession"/> + <see cref="ReaderLinkPolicy"/>) ile YALNIZCA
/// dinler (reader'a bayt yazılmaz); her kopma türüyle, her yeniden bağlanma, en uzun chip'siz süre ve uzun sessizlikten sonraki ilk chip kaydedilir.</item>
/// <item>Saat: 30 sn'de bir kontrol portundan YALNIZCA metin getdate (reader saati DEĞİŞTİRİLMEZ, IP-X gönderilmez); reader − NTP, belirsizlik,
/// ortak karar ve AYRICA Windows saati − NTP; kendiliğinden karar değişimleri sayılır. NTP 5 dk'da bir hassas yenilenir.</item>
/// <item>Bu bilgisayarın ağ bağdaştırıcısı olayları (bağlantı düştü / hız değişti; Windows Sistem günlüğü, salt okunur) aynı zaman çizgisine eklenir —
/// kopmanın kaynağı (reader / ağ / bu bilgisayar) ayrılabilsin.</item>
/// </list>
/// Çıktı <c>kararlilik.csv</c> + <c>kararlilik-ozet.txt</c>. Aynı reader'ın 9999 portuna aynı anda YBT / Dashboard bağlıysa saat ölçümleri reddedilebilir
/// (yanıtlar bütün bağlantılara yazılır) — izleme sırasında YBT'yi kapatın ya da reader'ın bağlantısını kesin.
/// </summary>
public static class ReaderStabilityMonitor
{
    public static readonly TimeSpan ClockInterval = TimeSpan.FromSeconds(30);

    /// <summary>Bu süreden uzun chip'siz aradan sonra gelen ilk chip ayrıca kaydedilir.</summary>
    public static readonly TimeSpan LongSilence = TimeSpan.FromMinutes(5);

    public static async Task<string> RunAsync(string host, string outDir, TimeSpan duration, int dataPort = 10000, int controlPort = IpicoControlProtocol.DefaultPort,
        IReferenceTimeSource? timeSource = null, Func<DateTime, DateTime, IReadOnlyList<string>>? adapterEvents = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outDir);
        string csv = Path.Combine(outDir, "kararlilik.csv");
        File.WriteAllText(csv, "zaman;dakika;tur;ayrinti\r\n", new UTF8Encoding(true));
        var run = new StabilityRun { Host = host, DataPort = dataPort, ControlPort = controlPort, Started = DateTime.Now };
        var sw = Stopwatch.StartNew();
        var gate = new Lock();
        void Event(string kind, string detail)
        {
            var e = new StabilityEvent(DateTime.Now, sw.Elapsed.TotalMinutes, kind, detail);
            lock (gate)
            {
                run.Events.Add(e);
                File.AppendAllText(csv, string.Join(";", e.LocalTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    e.Minute.ToString("0.00", CultureInfo.InvariantCulture), e.Kind, e.Detail.Replace(";", ",").Replace("\r", " ").Replace("\n", " ")) + "\r\n", Encoding.UTF8);
            }
        }

        IPAddress? local = IPAddress.TryParse(host, out var ip) ? LocalRoute.SameSubnet(LocalRoute.Current(), ip).FirstOrDefault()?.Address : null;
        long lastLineTicks = 0;
        var session = new ReaderSession(() => new TcpLineTransport(host, dataPort, TimeSpan.FromSeconds(5), local));
        session.StatusChanged += s => Event("veri-durum", s.State + (s.Detail is { Length: > 0 } d ? " — " + d : ""));
        session.ErrorOccurred += m => Event("veri-kopma", m);
        session.LineReceived += l =>
        {
            lock (gate)
            {
                run.Lines++;
                if (IpicoLineParser.Parse(l.Raw.Trim()).Kind == RecordKind.TagRead) run.TagReads++;
                var now = Stopwatch.GetTimestamp();
                if (lastLineTicks != 0)
                {
                    var gap = Stopwatch.GetElapsedTime(lastLineTicks, now);
                    if (gap > run.LongestSilence) run.LongestSilence = gap;
                    if (gap >= LongSilence) Event("ilk-chip", $"{gap.TotalMinutes:0.0} dk chip'siz aradan sonra ilk satır alındı (bağlantı kopmadan).");
                }
                lastLineTicks = now;
            }
        };

        var reference = new ReferenceClock(timeSource ?? new SntpTimeSource(), ReferenceClock.DefaultServers);
        var zone = ReaderClockMath.TurkeyZone();
        IpicoControlClient? client = null;
        session.Start();
        long nextNtp = 0;
        try
        {
            while (sw.Elapsed < duration)
            {
                long tick = sw.ElapsedMilliseconds;
                if (tick >= nextNtp)
                {
                    bool ok = await reference.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
                    nextNtp = tick + (long)(ok ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(30)).TotalMilliseconds;
                }
                double minute = sw.Elapsed.TotalMinutes;
                try
                {
                    if (client is null || !client.IsAlive)
                    {
                        if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
                        client = await IpicoControlClient.ConnectAsync(host, controlPort, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                        await client.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
                        await client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    }
                    var row = await ReaderClockMonitor.ProbeAsync(client, ipx: false, reference, zone, minute, ct).ConfigureAwait(false);
                    lock (gate) run.Clock.Add(row);
                    if (reference.Current is { } r) lock (gate) run.WindowsVsNtp.Add((minute, r.PcOffset.TotalMilliseconds));
                    Event("saat", row.DriftMs is { } dm
                        ? $"reader − NTP {dm:+0;-0} ms ±{row.UncertaintyMs:0} ms → {row.Verdict}; Windows − NTP {reference.Current?.PcOffset.TotalMilliseconds:+0;-0} ms"
                        : $"ölçülemedi: {row.Error}");
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or NotSupportedException or System.Net.Sockets.SocketException)
                {
                    lock (gate) run.Clock.Add(new ClockMonitorRow(DateTime.Now, minute, "getdate", null, null, null, 0, null, ex.Message));
                    Event("saat", "ölçülemedi: " + ex.Message);
                    if (client is not null)
                    {
                        await client.DisposeAsync().ConfigureAwait(false);
                        client = null;
                    }
                }
                var wait = TimeSpan.FromMilliseconds(tick) + ClockInterval - sw.Elapsed;
                if (sw.Elapsed + wait > duration) wait = duration - sw.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
            await session.StopAsync().ConfigureAwait(false);
        }
        run.Duration = sw.Elapsed;
        if (adapterEvents is not null)
        {
            try
            {
                foreach (var e in adapterEvents(run.Started, DateTime.Now)) run.AdapterEvents.Add(e);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or IOException)
            {
                run.AdapterEvents.Add("Ağ bağdaştırıcısı olayları okunamadı: " + ex.Message);
            }
        }
        string summary = Summarize(run);
        File.WriteAllText(Path.Combine(outDir, "kararlilik-ozet.txt"), summary, new UTF8Encoding(true));
        return summary;
    }

    /// <summary>Özet (saf; test edilir). Yalnızca ölçüleni yazar; ölçülmeyen değer "ölçülmedi".</summary>
    public static string Summarize(StabilityRun run)
    {
        var ic = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"YBT Revizyon 103 — reader bağlantı + zaman kararlılığı (SALT OKUNUR) — reader {run.Host} (veri {run.DataPort}, kontrol {run.ControlPort}), " +
                      $"başlangıç {run.Started:dd.MM.yyyy HH:mm:ss}, süre {run.Duration.TotalMinutes:0.0} dk.");
        sb.AppendLine("Reader'a veri portundan bayt yazılmadı; kontrol portundan yalnızca help / getdate; reader saati değiştirilmedi.");
        sb.AppendLine();
        var drops = run.Events.Where(e => e.Kind == "veri-kopma").ToList();
        sb.AppendLine("VERİ BAĞLANTISI");
        sb.AppendLine($"  kopma: {drops.Count}; alınan satır: {run.Lines}, chip okuması: {run.TagReads}; en uzun chip'siz süre: {run.LongestSilence.TotalMinutes.ToString("0.0", ic)} dk");
        foreach (var g in drops.GroupBy(e => KindOf(e.Detail))) sb.AppendLine($"  {g.Key}: {g.Count()}");
        foreach (var e in drops.Take(20)) sb.AppendLine($"    {e.LocalTime:HH:mm:ss} — {e.Detail}");
        sb.AppendLine();
        var ok = run.Clock.Where(r => r.DriftMs is not null).ToList();
        sb.AppendLine("ZAMAN (reader − NTP; tolerans ±500 ms, artırılmadı)");
        sb.AppendLine($"  ölçüm: {run.Clock.Count}, başarılı: {ok.Count}, başarısız: {run.Clock.Count - ok.Count}");
        if (ok.Count > 0)
        {
            foreach (int m in new[] { 0, 5, 15, 30, 60 })
            {
                var near = ok.MinBy(r => Math.Abs(r.Minute - m))!;
                if (Math.Abs(near.Minute - m) <= 1.0)
                    sb.AppendLine(string.Create(ic, $"  {m,2}. dk: {near.DriftMs:+0;-0} ms ±{near.UncertaintyMs:0} ms → {near.Verdict}"));
            }
            sb.AppendLine(string.Create(ic, $"  en küçük / en büyük: {ok.Min(r => r.DriftMs):+0;-0} / {ok.Max(r => r.DriftMs):+0;-0} ms"));
            int changes = 0;
            for (int i = 1; i < ok.Count; i++) if (ok[i].Verdict != ok[i - 1].Verdict) changes++;
            sb.AppendLine($"  kendiliğinden karar değişimi: {changes}");
            sb.AppendLine($"  karar dağılımı: {string.Join(", ", ok.GroupBy(r => r.Verdict).Select(g => $"{g.Key} {g.Count()}"))}");
        }
        if (run.WindowsVsNtp.Count > 0)
        {
            sb.AppendLine(string.Create(ic, $"  Windows saati − NTP (ayrı): {run.WindowsVsNtp.Min(x => x.Ms):+0;-0} … {run.WindowsVsNtp.Max(x => x.Ms):+0;-0} ms") +
                          " (reader kararını ETKİLEMEZ; YBT reader'ı NTP ile karşılaştırır)");
        }
        else sb.AppendLine("  Windows saati − NTP: ölçülmedi (NTP referansı yok).");
        sb.AppendLine();
        sb.AppendLine("BU BİLGİSAYARIN AĞ BAĞDAŞTIRICISI (Windows Sistem günlüğü)");
        if (run.AdapterEvents.Count == 0) sb.AppendLine("  olay yok (ya da okunmadı).");
        foreach (var e in run.AdapterEvents.Take(40)) sb.AppendLine("  " + e);
        if (drops.Count > 0 && run.AdapterEvents.Count > 0)
            sb.AppendLine("  Not: kopma zamanları bağdaştırıcının \"bağlantı düştü\" olaylarıyla örtüşüyorsa kaynak reader değil, bu bilgisayarın fiziksel Ethernet bağlantısıdır (kablo / switch portu / ağ kartı).");
        return sb.ToString();
    }

    private static string KindOf(string detail) =>
        detail.Contains("hiçbir TCP yanıtı", StringComparison.Ordinal) ? "ağ sessiz (~60 sn yanıt yok)"
        : detail.Contains("bu bilgisayarda kesildi", StringComparison.Ordinal) ? "bu bilgisayarda kesildi"
        : detail.Contains("sıfırladı", StringComparison.Ordinal) ? "reader sıfırladı"
        : detail.Contains("kapattı", StringComparison.Ordinal) ? "reader kapattı"
        : "diğer";
}
