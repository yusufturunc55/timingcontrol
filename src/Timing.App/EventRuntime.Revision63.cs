using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>Revizyon 63: "Zamanı Eşitle" sonucu. <see cref="Done"/> yalnızca setdate gönderildi, reader yanıtladı VE yeniden ölçümde fark tolerans içinde.</summary>
/// <param name="ReferenceVerified">Eşitleme NTP ile doğrulanmış referansa göre yapıldı (false = bilgisayar saati, NTP doğrulanmadı).</param>
public sealed record ReaderClockSyncResult(bool Done, string Message, bool ReferenceVerified, TimeSpan? DriftBefore, TimeSpan? DriftAfter,
    TimeSpan? UncertaintyAfter, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies, ReaderControlReport? Before, ReaderControlReport? After);

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 63: saat işlemleri kaydı (YBT.db meta, JSON listesi, en çok 200; ham okuma / sonuç DEĞİŞMEZ).</summary>
    public const string ClockOperationsKey = "reader_clock_operations_r63";

    /// <summary>Doğrudan ölçüm bu süre boyunca durum ışığında esas alınır (sonra canlı okuma tahminine dönülür).</summary>
    public static readonly TimeSpan DirectClockValidFor = TimeSpan.FromMinutes(15);

    /// <summary>Revizyon 63: IPICO kontrol portu (belgelenmiş 9999; testte sahte sunucunun portu).</summary>
    public int IpicoControlPort { get; set; } = IpicoControlProtocol.DefaultPort;

    /// <summary>Revizyon 63: yerel ağ adresleri (testte sabit liste).</summary>
    public Func<IReadOnlyList<LocalAddress>> LocalAddresses { get; set; } = LocalRoute.Current;

    private readonly ConcurrentDictionary<int, DirectClockMeasurement> _directClock = new();
    private readonly SemaphoreSlim _controlGate = new(1, 1);

    /// <summary>Son doğrudan (getdate) ölçüm, süresi dolmadıysa.</summary>
    public DirectClockMeasurement? DirectClockOf(int readerId) =>
        _directClock.TryGetValue(readerId, out var m) && DateTime.UtcNow - m.MeasuredUtc <= DirectClockValidFor ? m : null;

    /// <summary>
    /// Revizyon 63: reader saatini değiştirmeyi engelleyen durum — resmi start verilmiş ve sonuçları kesinleşmemiş yarış (aktif yarış), simülasyon,
    /// salt okunur yarış. Engel yoksa null. Saat ÖLÇMEK her zaman serbesttir.
    /// </summary>
    public string? ClockChangeBlocker()
    {
        if (DataClass != DataClass.Real) return "Simülasyon yarışında gerçek reader saati değiştirilmez.";
        if (ReadOnly) return "Yarış salt okunur açık; reader saati değiştirilmez.";
        var started = Engine.Races.Where(r => r.GunTime is not null).Select(r => r.Name)
            .Concat(Groups.Where(g => g.GunTime is not null).Select(g => g.Name)).ToList();
        if (started.Count > 0 && !ResultsFinal)
        {
            return $"Aktif yarış var: resmi start verilmiş ({string.Join(", ", started)}) ve sonuçlar kesinleşmedi. Yarış sırasında reader saati " +
                   "değiştirilmez (geçiş zamanları etkilenir); eşitlemeyi yarış başlamadan önce yapın. Saat ölçümü yapılabilir.";
        }
        return null;
    }

    private (ReaderRuntime Reader, string? Problem) ControlTarget(int readerId)
    {
        var r = Readers.FirstOrDefault(x => x.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        var c = r.Config;
        if (IsFileReader(c)) return (r, "Dosya kaynağı; bağlanılacak cihaz yok.");
        if (IsRemovedReader(c.Id)) return (r, "Reader yarıştan kaldırıldı.");
        if (HasNoAddress(c) || !IPAddress.TryParse(c.Host.Trim(), out _)) return (r, "Reader IP adresi tanımlı değil.");
        return (r, null);
    }

    /// <summary>Kontrol bağlantısını reader ile aynı alt ağdaki yerel adresten açar (Wi-Fi'ye sapmasın). Windows ağ ayarı değiştirilmez.</summary>
    private async Task<(IpicoControlClient Client, string Interface)> OpenControlAsync(ReaderConfig c, CancellationToken ct)
    {
        var target = IPAddress.Parse(c.Host.Trim());
        var same = LocalRoute.SameSubnet(LocalAddresses(), target);
        var local = same.FirstOrDefault()?.Address;
        string iface = ReaderClockProbe.Describe(local, same);
        try
        {
            var client = await IpicoControlClient.ConnectAsync(target.ToString(), IpicoControlPort, local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            return (client, iface);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException)
        {
            throw new IOException($"Reader kontrol portuna ({target}:{IpicoControlPort}) ulaşılamadı — yerel arayüz: {iface}. {ex.Message} " +
                                  "Reader açık mı, Ethernet kablosu takılı mı, IP adresi doğru mu? (Windows ağ ayarları değiştirilmedi.)", ex);
        }
    }

    /// <summary>
    /// Revizyon 63: reader saatini DOĞRUDAN ölçer — 9999 kontrol portuna ayrı TCP bağlantısı, <c>help</c> (komut listesi denetimi) ve art arda
    /// <c>getdate</c>. Ham chip veri bağlantısına dokunulmaz, reader'a saat AYARLAMA komutu gönderilmez. Başarılıysa ölçüm durum ışığında esas alınır.
    /// </summary>
    public async Task<ReaderControlReport> MeasureReaderClockAsync(int readerId, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        var c = reader.Config;
        if (problem is not null) return new ReaderControlReport(false, problem, null, "", false, $"{c.Host}:{IpicoControlPort}", "");
        await _controlGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await MeasureCoreAsync(c, ct).ConfigureAwait(false);
        }
        finally
        {
            _controlGate.Release();
        }
    }

    private async Task<ReaderControlReport> MeasureCoreAsync(ReaderConfig c, CancellationToken ct, IpicoControlClient? open = null, string? openIface = null)
    {
        string endpoint = $"{c.Host.Trim()}:{IpicoControlPort}";
        IpicoControlClient? client = open;
        string iface = openIface ?? "";
        try
        {
            string help = "";
            if (client is null)
            {
                (client, iface) = await OpenControlAsync(c, ct).ConfigureAwait(false);
                await client.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
                help = await client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            var (lo, hi, samples) = await ReaderClockProbe.MeasureAsync(client, ct).ConfigureAwait(false);
            var last = samples[^1];
            var m = new DirectClockMeasurement(c.Id, last.ReceivedUtc, TimeSpan.FromTicks((lo + hi) / 2), TimeSpan.FromTicks((hi - lo) / 2),
                samples.Min(s => s.RoundTrip), samples.Count, last.Reader.Zone, last.Reader.Raw, endpoint, iface);
            _directClock[c.Id] = m;
            string msg = $"Reader saati doğrudan ölçüldü (getdate): {c.Name} {endpoint}, yerel arayüz {iface}; son yanıt \"{last.Reader.Raw}\"; " +
                         $"reader − bilgisayar UTC {ReferenceClock.Ms(m.ReaderMinusPcUtc)} ±{m.HalfWidth.TotalMilliseconds:0} ms, " +
                         $"en küçük gecikme {m.RoundTrip.TotalMilliseconds:0} ms, {m.Queries} sorgu.";
            _log.Info("Revizyon 63: " + msg);
            return new ReaderControlReport(true, msg, m, help, IpicoControlProtocol.HelpListsDateCommands(help), endpoint, iface);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or InvalidDataException)
        {
            string msg = $"Reader saati okunamadı ({c.Name}, {endpoint}): {ex.Message}";
            _log.Warn("Revizyon 63: " + msg);
            return new ReaderControlReport(false, msg, null, client?.Transcript.ToString() ?? "", false, endpoint, iface);
        }
        finally
        {
            if (open is null && client is not null) await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Doğrudan ölçümün referansa göre raporu (Revizyon 54 hesabı; belirsizlik = ölçüm aralığı + referans).</summary>
    public ReaderClockReport ReportFor(DirectClockMeasurement m)
    {
        var utc = DateTime.UtcNow;
        var local = TimeZoneInfo.Local.GetUtcOffset(utc);
        return ReaderClockMath.Compute(m.ReaderMinusPcLocal(local), m.Queries, ReferenceClock?.Current,
            ReferenceClock?.StatusText ?? "Referans saat kaynağı yok (NTP ölçümü yapılmadı).", local, ReferenceZone.GetUtcOffset(utc), ClockTolerance, utc,
            readerUncertainty: m.HalfWidth, direct: true);
    }

    /// <summary>
    /// Revizyon 63: "Zamanı Eşitle" — belgelenmiş <c>setdate.yymmddHH:MM:SS</c> ile. Sıra: engel denetimi (aktif yarış), referans (NTP; yoksa yalnızca
    /// <paramref name="usePcReference"/> ile bilgisayar saati), help'te komut listesi, önce ölçüm, saat diliminin korunması (reader'ın saat dilimi
    /// VARSAYILMAZ: ölçülen 15 dk katı fark aynen bırakılır, yalnızca sapma düzeltilir), saniye sınırına zamanlanmış komut, yanıt denetimi,
    /// yeniden ölçüm (gerekirse ölçülen artıkla en çok bir düzeltme daha). Ham okumalar, sonuçlar, reader hafızası DEĞİŞMEZ; reader yeniden başlatılmaz.
    /// </summary>
    public async Task<ReaderClockSyncResult> SyncReaderClockAsync(int readerId, string approvedBy, bool usePcReference = false, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        var c = reader.Config;
        string who = approvedBy.Trim().Length > 0 ? approvedBy.Trim() : "—";
        var commands = new List<string>();
        var replies = new List<string>();
        ReaderClockSyncResult Fail(string why, ReaderControlReport? before = null, ReaderControlReport? after = null, TimeSpan? d0 = null, TimeSpan? d1 = null)
        {
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — UYGULANMADI / DOĞRULANMADI: {why} Ham kayıt zamanları değişmedi.";
            _log.Warn("Revizyon 63: " + text);
            RecordClockOperation(c, who, false, why, d0, d1, commands, replies);
            return new ReaderClockSyncResult(false, why, ReferenceClock?.Current is not null, d0, d1, null, commands, replies, before, after);
        }
        if (problem is not null) return Fail(problem);
        if (ClockChangeBlocker() is { } blocked) return Fail(blocked);
        if (string.IsNullOrWhiteSpace(approvedBy)) return Fail("Onaylayan kişi adı gerekli.");
        var reference = ReferenceClock?.Current;
        if (reference is null && !usePcReference)
            return Fail("Referans saat (NTP) doğrulanmadı. İnternet yoksa bilgisayar saatini referans almayı ayrıca onaylayın (bilgisayar saati NTP ile doğrulanmamış olur).");

        await _controlGate.WaitAsync(ct).ConfigureAwait(false);
        IpicoControlClient? client = null;
        try
        {
            string iface;
            try
            {
                (client, iface) = await OpenControlAsync(c, ct).ConfigureAwait(false);
                await client.DrainAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
                commands.Add(IpicoControlProtocol.HelpCommand);
            }
            catch (IOException ex)
            {
                return Fail(ex.Message);
            }
            string help = await client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            if (!IpicoControlProtocol.HelpListsDateCommands(help))
            {
                return Fail("Reader'ın \"help\" yanıtı getdate / setdate komutlarını listelemiyor; bu cihaz / firmware ile belgelenmiş saat komutu doğrulanamadı, " +
                            "setdate GÖNDERİLMEDİ. Yanıt: " + Short(help));
            }
            var before = await MeasureCoreAsync(c, ct, client, iface).ConfigureAwait(false);
            commands.Add($"getdate ×{before.Measurement?.Queries ?? 0}");
            if (before.Measurement is not { } m0) return Fail(before.Message, before);

            TimeSpan pcOffset = reference?.PcOffset ?? TimeSpan.Zero;     // bilgisayar − referans (UTC)
            TimeSpan refUnc = reference?.Uncertainty ?? TimeSpan.Zero;
            TimeSpan refZone = ReferenceZone.GetUtcOffset(DateTime.UtcNow);
            // reader yerel − referans yerel = o + bilgisayar farkı − referans saat dilimi
            var (zone, drift0) = ReaderClockMath.SplitZone(m0.ReaderMinusPcUtc + pcOffset - refZone);
            // Hedef: reader yerel(t) = t − pcOffset + refZone + zone  (t = bilgisayar UTC). Saat dilimi farkı (zone) korunur.
            TimeSpan targetShift = -pcOffset + refZone + zone;
            TimeSpan correction = TimeSpan.Zero;
            ReaderControlReport after = before;
            TimeSpan drift1 = drift0;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                TimeSpan rtt = after.Measurement?.RoundTrip ?? m0.RoundTrip;
                DateTime now = client.NowUtc();
                DateTime targetLocal = (now + TimeSpan.FromMilliseconds(600) + targetShift).AddTicks(0);
                DateTime s = new DateTime(targetLocal.Ticks - targetLocal.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified).AddSeconds(1);
                DateTime sendAt = DateTime.SpecifyKind(s, DateTimeKind.Utc) - targetShift - TimeSpan.FromTicks(rtt.Ticks / 2) + correction;
                await ReaderClockProbe.WaitUntilAsync(client, sendAt, ct).ConfigureAwait(false);
                string cmd = IpicoControlProtocol.SetDateCommand(s);
                commands.Add(cmd);
                IpicoDateSample reply;
                try
                {
                    reply = await client.SetDateAsync(s, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is TimeoutException or IOException)
                {
                    return Fail($"setdate gönderildi ({cmd}) ama reader yanıtı alınamadı: {ex.Message} Reader saati yeniden ölçülmeli.", before, null, drift0);
                }
                replies.Add(reply.Reader.Raw);
                if (reply.Reader.Local < s.AddSeconds(-1) || reply.Reader.Local > s.AddSeconds(3))
                    return Fail($"Reader yanıtı ({reply.Reader.Raw}) gönderilen tarihi ({cmd}) göstermiyor; saat değişmemiş olabilir.", before, null, drift0);
                await Task.Delay(300, ct).ConfigureAwait(false);
                after = await MeasureCoreAsync(c, ct, client, iface).ConfigureAwait(false);
                commands.Add($"getdate ×{after.Measurement?.Queries ?? 0}");
                if (after.Measurement is not { } m1) return Fail("Eşitlemeden sonra reader saati ölçülemedi: " + after.Message, before, after, drift0);
                var (zone1, d1) = ReaderClockMath.SplitZone(m1.ReaderMinusPcUtc + pcOffset - refZone);
                drift1 = zone1 == zone ? d1 : d1 + zone1 - zone;
                if (drift1.Duration() + m1.HalfWidth + refUnc <= ClockTolerance) break;
                correction += drift1;   // reader ileride kaldıysa komut o kadar geç gönderilir (ve tersi)
            }
            var mAfter = after.Measurement!;
            TimeSpan unc = mAfter.HalfWidth + refUnc;
            bool ok = drift1.Duration() + unc <= ClockTolerance;
            string refText = reference is not null ? $"referans NTP {reference.Server}" : "referans BİLGİSAYAR SAATİ (NTP ile doğrulanmadı)";
            string zoneText = zone != TimeSpan.Zero
                ? $" Reader saat dilimi Türkiye saatinden {ReaderClockMath.ZoneText(zone)} farklı; saat dilimi DEĞİŞTİRİLMEDİ, yalnızca sapma düzeltildi."
                : "";
            string summary = $"önce {ReferenceClock.Ms(drift0)} (±{(m0.HalfWidth + refUnc).TotalMilliseconds:0} ms) → sonra {ReferenceClock.Ms(drift1)} " +
                             $"(±{unc.TotalMilliseconds:0} ms), tolerans ±{ClockTolerance.TotalMilliseconds:0} ms; {refText}; gönderilen: {string.Join(", ", commands.Where(x => x.StartsWith("setdate", StringComparison.Ordinal)))}; " +
                             $"yanıt: {string.Join(" | ", replies)}; arayüz {iface}.{zoneText}";
            if (!ok)
            {
                return Fail($"setdate uygulandı ama yeniden ölçümde fark tolerans içinde DOĞRULANAMADI: {summary}", before, after, drift0, drift1);
            }
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — reader saati değişti ve doğrulandı: {summary} Ham kayıt zamanları değişmedi.";
            _log.Info("Revizyon 63: " + text);
            RecordClockOperation(c, who, true, summary, drift0, drift1, commands, replies);
            string head = $"Reader saati başarıyla eşitlendi — eşitleme sonrası fark {ReferenceClock.Ms(drift1)} (±{unc.TotalMilliseconds:0} ms)" +
                          (reference is null ? " — bilgisayar saatine göre (NTP ile doğrulanmadı)." : ".");
            return new ReaderClockSyncResult(true, head + "\nAyrıntı: " + summary,
                reference is not null, drift0, drift1, unc, commands, replies, before, after);
        }
        finally
        {
            if (client is not null) await client.DisposeAsync().ConfigureAwait(false);
            _controlGate.Release();
        }
    }

    private static string Short(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length == 0 ? "(boş)" : s.Length > 300 ? s[..300] + "…" : s;
    }

    private sealed record ClockOperation(DateTime Utc, int ReaderId, string Reader, string Host, string ApprovedBy, bool Done, string Detail,
        double? DriftBeforeMs, double? DriftAfterMs, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies);

    /// <summary>Saat işlemini yarış dosyasına (meta) da yazar — yalnızca gerçek ve yazılabilir yarışta. Okuma / sonuç verisine dokunmaz.</summary>
    private void RecordClockOperation(ReaderConfig c, string who, bool done, string detail, TimeSpan? d0, TimeSpan? d1, List<string> commands, List<string> replies)
    {
        if (DataClass != DataClass.Real || ReadOnly) return;
        try
        {
            var list = Db.GetSetting(ClockOperationsKey) is { Length: > 0 } json ? JsonSerializer.Deserialize<List<ClockOperation>>(json) ?? [] : [];
            list.Add(new ClockOperation(DateTime.UtcNow, c.Id, c.Name, c.Host, who, done, detail, d0?.TotalMilliseconds, d1?.TotalMilliseconds, [.. commands], [.. replies]));
            if (list.Count > 200) list.RemoveRange(0, list.Count - 200);
            Db.SetSetting(ClockOperationsKey, JsonSerializer.Serialize(list));
        }
        catch (JsonException ex)
        {
            _log.Error("Saat işlemi kaydı okunamadı (reader_clock_operations_r63); yeni kayıt yazılmadı, günlükte var.", ex);
        }
    }

    /// <summary>Kayıtlı saat işlemleri sayısı (tanılama / test).</summary>
    public int ClockOperationCount()
    {
        if (Db.GetSetting(ClockOperationsKey) is not { Length: > 0 } json) return 0;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetArrayLength();
    }
}
