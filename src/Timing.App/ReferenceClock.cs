using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;

namespace Timing.App;

/// <summary>
/// Revizyon 54: referans zaman ölçümü. <see cref="PcOffset"/> = bu bilgisayarın saati − referans saat (UTC düzleminde; + = bilgisayar ileride).
/// <see cref="RoundTrip"/> ağ gidiş-dönüş gecikmesi; ölçüm belirsizliği en çok bunun yarısıdır (<see cref="Uncertainty"/>).
/// </summary>
public sealed record ReferenceSample(string Server, DateTime MeasuredUtc, TimeSpan PcOffset, TimeSpan RoundTrip, int Stratum)
{
    public TimeSpan Uncertainty => TimeSpan.FromTicks(Math.Max(0, RoundTrip.Ticks / 2));
}

/// <summary>
/// Revizyon 54: referans zaman kaynağı. Bugün NTP (<see cref="SntpTimeSource"/>); merkezi sunucu kurulduğunda aynı arayüzle ortak zaman referansı
/// eklenebilir (bu revizyonda sunucu YOK). Kaynak reader'a hiçbir komut göndermez.
/// </summary>
public interface IReferenceTimeSource
{
    Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct);
}

/// <summary>
/// Revizyon 54: SNTP istemcisi (RFC 4330, UDP 123, yalnızca istek gönderir / yanıt okur). Yanıt doğrulanır: sunucu kipi, stratum 1–15, eşitlenmemiş
/// sunucu (LI = 3) reddedilir, yanıttaki "origin" zamanı gönderilen istekle aynı olmalı (başka paketin yanıtı kabul edilmez). Bilgisayar saati
/// DEĞİŞTİRİLMEZ; yalnızca fark ölçülür. Gidiş-dönüş süresi saat ayarından etkilenmeyen sayaçla (Stopwatch) ölçülür.
/// </summary>
public sealed class SntpTimeSource : IReferenceTimeSource
{
    private static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public async Task<ReferenceSample> QueryAsync(string server, TimeSpan timeout, CancellationToken ct)
    {
        using var udp = new UdpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var request = new byte[48];
        request[0] = 0x23; // LI 0, sürüm 4, istemci kipi (3)
        DateTime t1 = DateTime.UtcNow;
        long tick1 = Stopwatch.GetTimestamp();
        WriteTimestamp(request.AsSpan(40), t1);
        try
        {
            udp.Connect(server, 123);
            await udp.SendAsync(request, cts.Token).ConfigureAwait(false);
            var reply = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            var elapsed = Stopwatch.GetElapsedTime(tick1);
            DateTime t4 = t1 + elapsed;
            return Parse(server, request, reply.Buffer, t1, t4);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{server}: {timeout.TotalSeconds:0.#} sn içinde yanıt gelmedi.");
        }
    }

    /// <summary>Yanıtı doğrular ve farkı hesaplar (test edilebilir; ağ kullanmaz).</summary>
    public static ReferenceSample Parse(string server, ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply, DateTime t1, DateTime t4)
    {
        if (reply.Length < 48) throw new InvalidDataException($"{server}: NTP yanıtı kısa ({reply.Length} bayt).");
        int li = reply[0] >> 6;
        int mode = reply[0] & 0x7;
        int stratum = reply[1];
        if (mode != 4) throw new InvalidDataException($"{server}: NTP yanıtı sunucu kipinde değil (kip {mode}).");
        if (li == 3) throw new InvalidDataException($"{server}: sunucu saati eşitlenmemiş (LI = 3).");
        if (stratum is < 1 or > 15) throw new InvalidDataException($"{server}: geçersiz stratum ({stratum}).");
        if (!reply.Slice(24, 8).SequenceEqual(request.Slice(40, 8))) throw new InvalidDataException($"{server}: yanıt bu isteğe ait değil (origin zamanı uyuşmuyor).");
        DateTime t2 = ReadTimestamp(reply[32..]);
        DateTime t3 = ReadTimestamp(reply[40..]);
        if (t3 == NtpEpoch) throw new InvalidDataException($"{server}: yanıtta gönderim zamanı yok.");
        // Sunucu − istemci farkı θ = ((T2 − T1) + (T3 − T4)) / 2; gecikme δ = (T4 − T1) − (T3 − T2).
        long theta = ((t2 - t1).Ticks + (t3 - t4).Ticks) / 2;
        long delay = Math.Max(0, (t4 - t1).Ticks - (t3 - t2).Ticks);
        return new ReferenceSample(server, t4, TimeSpan.FromTicks(-theta), TimeSpan.FromTicks(delay), stratum);
    }

    public static void WriteTimestamp(Span<byte> target, DateTime utc)
    {
        long ticks = (utc - NtpEpoch).Ticks;
        ulong seconds = (ulong)(ticks / TimeSpan.TicksPerSecond);
        ulong fraction = (ulong)((ticks % TimeSpan.TicksPerSecond) * 0x1_0000_0000L / TimeSpan.TicksPerSecond);
        BinaryPrimitives.WriteUInt32BigEndian(target, (uint)seconds);
        BinaryPrimitives.WriteUInt32BigEndian(target[4..], (uint)fraction);
    }

    public static DateTime ReadTimestamp(ReadOnlySpan<byte> source)
    {
        ulong seconds = BinaryPrimitives.ReadUInt32BigEndian(source);
        ulong fraction = BinaryPrimitives.ReadUInt32BigEndian(source[4..]);
        long ticks = (long)seconds * TimeSpan.TicksPerSecond + (long)(fraction * TimeSpan.TicksPerSecond >> 32);
        return NtpEpoch.AddTicks(ticks);
    }
}

/// <summary>
/// Revizyon 54: uygulama genelindeki referans saat (yarış dosyasına yazılmaz). Sunucular sırayla denenir; ilk doğrulanmış yanıt saklanır.
/// Ölçüm <see cref="ValidFor"/> boyunca "doğrulanmış" sayılır; internet yoksa ya da yanıt doğrulanamazsa referans DOĞRULANMAMIŞ kalır ve
/// hiçbir reader yeşil gösterilmez. Yerel okuma ve hesaplar bundan etkilenmez.
/// </summary>
public sealed class ReferenceClock(IReferenceTimeSource source, IReadOnlyList<string> servers, Func<DateTime>? utcNow = null)
{
    private readonly Func<DateTime> _now = utcNow ?? (() => DateTime.UtcNow);
    private readonly Lock _gate = new();
    private ReferenceSample? _last;
    private string? _lastError;
    private DateTime? _lastAttemptUtc;

    /// <summary>Türkiye saatinin dayanağı: ulusal zaman (TÜBİTAK UME) ve yedek havuz. Ayarlardan değiştirilebilir.</summary>
    public static readonly IReadOnlyList<string> DefaultServers = ["time.ume.tubitak.gov.tr", "tr.pool.ntp.org"];

    public IReadOnlyList<string> Servers { get; } = [.. servers.Select(s => s.Trim()).Where(s => s.Length > 0)];
    public TimeSpan ValidFor { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Gidiş-dönüşü bundan uzun ölçüm güvenilir sayılmaz (belirsizlik çok büyük).</summary>
    public TimeSpan MaxRoundTrip { get; init; } = TimeSpan.FromSeconds(1);

    public event Action? Changed;

    public ReferenceSample? Last
    {
        get { lock (_gate) return _last; }
    }

    public string? LastError
    {
        get { lock (_gate) return _lastError; }
    }

    public DateTime? LastAttemptUtc
    {
        get { lock (_gate) return _lastAttemptUtc; }
    }

    /// <summary>Geçerli (süresi dolmamış) referans ölçümü; yoksa null.</summary>
    public ReferenceSample? Current
    {
        get
        {
            lock (_gate) return _last is { } s && _now() - s.MeasuredUtc <= ValidFor ? s : null;
        }
    }

    public bool IsVerified => Current is not null;

    /// <summary>Kısa durum metni (kart ipucu, ayarlar).</summary>
    public string StatusText
    {
        get
        {
            if (Current is { } s)
            {
                return $"Referans saat doğrulandı: {s.Server} (stratum {s.Stratum}), bilgisayar saati farkı {Ms(s.PcOffset)}, belirsizlik ±{s.Uncertainty.TotalMilliseconds:0} ms, " +
                       $"ölçüm {s.MeasuredUtc.ToLocalTime():HH:mm:ss}.";
            }
            if (Servers.Count == 0) return "Referans saat sunucusu tanımlı değil; reader saatleri doğrulanamaz.";
            return LastError is { } e
                ? "Referans saat doğrulanamadı (internet yok ya da sunucu yanıt vermedi): " + e
                : "Referans saat henüz ölçülmedi.";
        }
    }

    /// <summary>Sunucuları sırayla dener. Başarılıysa true. Hata fırlatmaz; neden <see cref="LastError"/>'dadır.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        var errors = new List<string>();
        foreach (string server in Servers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sample = await source.QueryAsync(server, Timeout, ct).ConfigureAwait(false);
                if (sample.RoundTrip > MaxRoundTrip)
                {
                    errors.Add($"{server}: gidiş-dönüş {sample.RoundTrip.TotalMilliseconds:0} ms (çok yüksek, belirsiz)");
                    continue;
                }
                lock (_gate)
                {
                    _last = sample with { MeasuredUtc = _now() };
                    _lastError = null;
                    _lastAttemptUtc = _now();
                }
                Changed?.Invoke();
                return true;
            }
            catch (Exception ex) when (ex is SocketException or TimeoutException or InvalidDataException or IOException or ArgumentException)
            {
                errors.Add($"{server}: {ex.Message}");
            }
        }
        lock (_gate)
        {
            _lastError = errors.Count > 0 ? string.Join("; ", errors) : "sunucu tanımlı değil";
            _lastAttemptUtc = _now();
        }
        Changed?.Invoke();
        return false;
    }

    public static string Ms(TimeSpan t) =>
        (t >= TimeSpan.Zero ? "+" : "−") + t.Duration().TotalMilliseconds.ToString("N0", CultureInfo.CurrentCulture) + " ms";
}
