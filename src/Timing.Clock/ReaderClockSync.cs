using System.Diagnostics;
using Timing.Reader;

namespace Timing.Clock;

/// <summary>
/// Revizyon 65: reader saatinin <c>getdate</c> ile hızlı ve kesin sınırlı ölçümü. Sınırlar yalnızca GERÇEK yanıtlardan hesaplanır
/// (<see cref="ReaderClockInterval.Bounds"/>); önceki ölçüm / beklenen değer (<c>prior</c>) yalnızca sorguların ZAMANLAMASINDA kullanılır.
/// Gerçek cihazda ölçülen: ağ gidiş-dönüşü ~1–2 ms, getdate yanıtı ~42 ms (reader'ın komut işleme süresi; ardışık komutlar sırayla işlenir).
/// Reader saati bu ~42 ms'nin hangi anında okuduğunu bildirmez → kesin yarı genişlik en iyi durumda gidiş-dönüşün yarısıdır (~21 ms).
/// </summary>
/// <remarks>Revizyon 100: <paramref name="ipx"/> = true → IPICO Dashboard yöntemi, IP-X Get-Date (<c>ab00000222</c>): yanıt saniyenin yüzde biri
/// çözünürlüğünde olduğundan saniye geçişi BEKLENMEZ; art arda birkaç sorgunun aralık kesişimi kullanılır (her yanıt ±10 ms kabul edilir).</remarks>
public sealed class ReaderClockProbeSession(IpicoControlClient client, bool ipx = false)
{
    /// <summary>Revizyon 100: IP-X ölçümünde sorgu sayısı (art arda; aralık kesişimi).</summary>
    public const int IpxQueries = 5;

    /// <summary>Revizyon 100: bu ölçüm IP-X (Dashboard yöntemi) ile mi yapıldı.</summary>
    public bool Ipx { get; } = ipx;

    /// <summary>getdate yanıt süresi sınırı (gerçek cihazda ~42–60 ms; 1 sn bol pay — gereksiz uzun bekleme yok).</summary>
    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Saniye geçişi en çok bu süre aranır (geçiş her saniye olur; aşılırsa reader yanıtları tutarsız sayılır).</summary>
    public static readonly TimeSpan TransitionLimit = TimeSpan.FromMilliseconds(2500);

    private readonly List<IpicoDateSample> _samples = [];
    private readonly int _unsolicitedAtStart = client.UnsolicitedReplies;

    public const string ForeignRepliesMessage = "Kontrol portunda istenmeyen saat yanıtları görüldü — büyük olasılıkla başka bir program da reader'ın 9999 portuna bağlı " +
        "ve sorgu yapıyor (reader yanıtları bütün bağlantılara yazar). Yanıtlar karışabileceği için ölçüm REDDEDİLDİ; diğer programı kapatıp yeniden deneyin.";

    public IReadOnlyList<IpicoDateSample> Samples => _samples;
    public (long Lo, long Hi)? Bounds { get; private set; }

    /// <summary>Kullanılan saniye geçişi sayısı (1 = yalnızca geçiş yakalandı; her ince ayar +1).</summary>
    public int Edges { get; private set; }

    public bool HasTransition => Ipx ? _samples.Count > 0 : _samples.Count > 1 && _samples.Max(s => s.Reader.Local) > _samples.Min(s => s.Reader.Local);
    public TimeSpan MinRoundTrip => _samples.Count > 0 ? _samples.Min(s => s.RoundTrip) : TimeSpan.Zero;
    public TimeSpan HalfWidth => Bounds is { } b ? TimeSpan.FromTicks((b.Hi - b.Lo) / 2) : TimeSpan.MaxValue;

    /// <summary>Reader yerel − bağlantı zaman çizgisi (UTC), kesin aralığın ortası.</summary>
    public TimeSpan Mid => Bounds is { } b ? TimeSpan.FromTicks((b.Lo + b.Hi) / 2) : throw new InvalidOperationException("Ölçüm yok.");

    /// <summary>Ölçümle elde edilebilecek en dar yarı genişlik (gidiş-dönüşün yarısı); buna yaklaşınca ek sorgu anlamsızdır.</summary>
    public TimeSpan Floor => Ipx ? TimeSpan.FromTicks((MinRoundTrip.Ticks + 2 * IpicoDateSample.IpxResolution.Ticks) / 2) : TimeSpan.FromTicks(MinRoundTrip.Ticks / 2);

    private async Task QueryAsync(CancellationToken ct)
    {
        _samples.Add(Ipx ? await client.GetDateIpxAsync(ReplyTimeout, ct).ConfigureAwait(false) : await client.GetDateAsync(ReplyTimeout, ct).ConfigureAwait(false));
        if (client.UnsolicitedReplies != _unsolicitedAtStart) throw new InvalidDataException(ForeignRepliesMessage);
        if (ReaderClockInterval.Bounds(_samples) is not { } b)
        {
            // Tutarsız yanıt: arkadan gelen asıl yanıt / başka bağlantının yanıtı var mı (nedeni doğru yazmak için kısa süre beklenir).
            // Revizyon 74: yük altında arkadan gelen yanıt bu süreden geç düşebiliyordu (neden yanlış yazılıyordu) → en az 100 ms; yalnızca ret yolunda.
            var wait = MinRoundTrip * 2 + TimeSpan.FromMilliseconds(10);
            await Task.Delay(wait < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : wait, ct).ConfigureAwait(false);
            client.DrainAvailable();
            throw new InvalidDataException(client.UnsolicitedReplies != _unsolicitedAtStart ? ForeignRepliesMessage
                : "Reader saat yanıtları tutarsız (zaman geri gitti ya da yanıt gecikti); ölçüm reddedildi.");
        }
        Bounds = b;
    }

    /// <summary>
    /// Saniye geçişini yakalar: art arda (beklemesiz) getdate, reader'ın saniyesi değişene kadar. <paramref name="prior"/> verilirse ilk sorgu
    /// beklenen geçişin hemen önüne zamanlanır (sorgu sayısı 2–4'e iner); beklenti yanlışsa geçiş yine aranır. Sonuç ±(2 × gidiş-dönüş) / 2.
    /// </summary>
    public async Task TransitionAsync((long Lo, long Hi)? prior, TimeSpan roundTripHint, CancellationToken ct)
    {
        if (Ipx)
        {
            // Revizyon 100: saniye geçişi gerekmez — art arda sorgu; ölçülebilecek en dar aralığa yaklaşınca durulur.
            for (int i = 0; i < IpxQueries; i++)
            {
                await QueryAsync(ct).ConfigureAwait(false);
                if (_samples.Count >= 2 && HalfWidth <= Floor + TimeSpan.FromMilliseconds(2)) break;
            }
            Edges = 1;
            return;
        }
        if (prior is { } p)
        {
            long lead = Math.Max(roundTripHint.Ticks, TimeSpan.FromMilliseconds(20).Ticks) * 3 / 2 + TimeSpan.FromMilliseconds(8).Ticks;
            long now = client.NowUtc().Ticks;
            long edge = CeilSecond(now + TimeSpan.FromMilliseconds(3).Ticks + p.Hi + lead);
            await ReaderClockProbe.WaitUntilAsync(client, new DateTime(edge - p.Hi - lead, DateTimeKind.Utc), ct).ConfigureAwait(false);
        }
        var started = Stopwatch.GetTimestamp();
        do
        {
            if (Stopwatch.GetElapsedTime(started) > TransitionLimit)
                throw new InvalidDataException($"Reader saati {TransitionLimit.TotalSeconds:0.#} sn içinde saniye değiştirmedi ({_samples.Count} getdate); ölçüm reddedildi.");
            await QueryAsync(ct).ConfigureAwait(false);
        }
        while (!HasTransition);
        Edges = 1;
    }

    /// <summary>
    /// Bir sonraki saniye geçişine dengeli bölen tek sorgu: x = (alt + üst + gidiş-dönüş) / 2 noktasına zamanlanır; yanıt hangi saniyeyi gösterirse
    /// göstersin aralık (genişlik + gidiş-dönüş) / 2'ye iner. Her ince ayar bir saniye geçişi bekler (~1 sn).
    /// </summary>
    public async Task RefineAsync(CancellationToken ct)
    {
        if (Bounds is not { } b) throw new InvalidOperationException("Önce saniye geçişi yakalanmalı.");
        if (Ipx)
        {
            await QueryAsync(ct).ConfigureAwait(false);   // Revizyon 100: IP-X'te ek sorgu beklemesizdir
            Edges++;
            return;
        }
        long x = (b.Lo + b.Hi + MinRoundTrip.Ticks) / 2;
        long now = client.NowUtc().Ticks;
        long edge = CeilSecond(now + TimeSpan.FromMilliseconds(3).Ticks + x);
        await ReaderClockProbe.WaitUntilAsync(client, new DateTime(edge - x, DateTimeKind.Utc), ct).ConfigureAwait(false);
        await QueryAsync(ct).ConfigureAwait(false);
        Edges++;
    }

    public static long CeilSecond(long ticks) => ticks % TimeSpan.TicksPerSecond == 0 ? ticks : ticks - ticks % TimeSpan.TicksPerSecond + TimeSpan.TicksPerSecond;
}

/// <summary>Revizyon 65: eşitleme sınırları (hedefler kullanıcı talebi; başarı ölçütü yine yarışın saat toleransıdır).</summary>
/// <param name="Target">Hedef: |fark| + ölçüm belirsizliği bu değerin içindeyse saat DEĞİŞTİRİLMEZ / hedef sağlandı sayılır (50 ms).</param>
/// <param name="Ideal">İdeal fark (10 ms): ölçülen artık bundan ve ölçüm yarı genişliğinden büyükse en çok bir düzeltme daha yapılır.</param>
/// <param name="Tolerance">Başarı (doğrulandı) ölçütü: |fark| + belirsizlik ≤ tolerans (Ayarlar → saat toleransı).</param>
public sealed record ReaderClockSyncPolicy(TimeSpan Target, TimeSpan Ideal, TimeSpan Tolerance, int MaxSetDates = 2, int MaxRefineEdges = 2)
{
    public static ReaderClockSyncPolicy For(TimeSpan tolerance) => new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(10), tolerance);
}

/// <summary>Revizyon 65: eşitleme çekirdeğinin sonucu (EventRuntime kayıt / mesaj üretir).</summary>
public sealed class ReaderClockSyncOutcome
{
    public string? Failure { get; set; }
    public bool Changed { get; set; }
    public bool Verified { get; set; }
    public bool TargetMet { get; set; }
    public ReferenceSample? Reference { get; set; }
    public TimeSpan TimelineMinusReference { get; set; }
    public TimeSpan ReferenceUncertainty { get; set; }
    public TimeSpan Zone { get; set; }
    public TimeSpan? DriftBefore { get; set; }
    public TimeSpan? UncertaintyBefore { get; set; }
    public TimeSpan? DriftAfter { get; set; }
    public TimeSpan? UncertaintyAfter { get; set; }
    public ReaderClockProbeSession? Before { get; set; }
    public ReaderClockProbeSession? After { get; set; }
    public TimeSpan ApplyDelayUsed { get; set; }
    public TimeSpan? ApplyDelayMeasured { get; set; }
    public int SetDates { get; set; }
    public int Queries { get; set; }
    public TimeSpan Duration { get; set; }
    public List<string> Commands { get; } = [];
    public List<string> Replies { get; } = [];
    public List<string> Phases { get; } = [];

    /// <summary>Revizyon 100: IP-X (Dashboard) yöntemi kullanıldı.</summary>
    public bool Ipx { get; set; }

    /// <summary>Revizyon 101: işlem reader'ın geçici "meşgul" yanıtıyla (<see cref="ReaderBusyException"/>) kesildi — yeniden denenebilir.</summary>
    public bool Busy { get; set; }

    /// <summary>Revizyon 100: reader IP-X Set-Date onayını (ab..0001..) gönderdi.</summary>
    public bool AckReceived { get; set; }

    /// <summary>
    /// Revizyon 107: saat ayarı IP-X Set-Date çerçevesiyle gönderildi ama ölçüm metin getdate ile (IPICO Dashboard'un Elite reader yöntemi: Set Time
    /// düğmesi 9999'a yalnızca <c>ab000701…</c> gönderir). Başarı reader onayına değil, bağımsız getdate yeniden ölçümüne bağlıdır.
    /// </summary>
    public bool IpxSet { get; set; }

    /// <summary>Revizyon 107: IP-X Set-Date gönderildi, onay gelmedi ve yeniden ölçümde saat DEĞİŞMEMİŞTİ → aynı eşitlemede metin setdate kullanıldı.</summary>
    public bool IpxSetIneffective { get; set; }
    public List<ReaderClockProbeSession> Probes { get; } = [];
    public string PhaseText => string.Join(", ", Phases);
}

/// <summary>
/// Revizyon 65: hızlı ve yüksek hassasiyetli eşitleme çekirdeği (ağ: yalnızca verilen kontrol bağlantısı; komutlar yalnızca getdate / setdate).
/// Sıra: (1) önce ölçüm — saniye geçişi, gerekirse ek ince ayar; aynı anda referans (NTP) yenilenir; (2) güvenilir ölçümle hedef içindeyse saat
/// DEĞİŞTİRİLMEZ; (3) setdate, referans saniye sınırına komut işleme gecikmesi (önceki eşitlemelerde ÖLÇÜLEN; yoksa getdate gidiş-dönüşü) kadar
/// erken gönderilir; (4) yeniden ölçüm (beklenen değere zamanlı 2–4 sorgu, belirsizse ek ince ayar); (5) ölçülen artık anlamlıysa EN ÇOK bir
/// düzeltme daha. Zamanlar bağlantının tekdüze zaman çizgisinde (Stopwatch) — Windows saati değişse de etkilenmez.
/// </summary>
public static class ReaderClockSynchronizer
{
    /// <summary>Kullanılan protokol (ekranda gösterilir).</summary>
    public const string ProtocolText = "IPICO ASCII kontrol portu (getdate / setdate.yymmddHH:MM:SS, saniye çözünürlüğü)";

    /// <summary>Revizyon 100: IPICO Dashboard yöntemi (aynı 9999 portu).</summary>
    public const string IpxProtocolText = "IPICO IP-X kontrol çerçeveleri (Get-Date ab00000222 / Set-Date ab000701…, saniyenin yüzde biri; IPICO Dashboard yöntemi)";

    public static string ProtocolTextFor(bool ipx) => ipx ? IpxProtocolText : ProtocolText;

    /// <summary>Revizyon 107: ölçüm metin getdate, ayar IP-X Set-Date (Dashboard'un Elite reader'da gönderdiği tek çerçeve).</summary>
    public const string IpxSetProtocolText = "IPICO kontrol portu: ölçüm getdate, saat ayarı IP-X Set-Date ab000701… (IPICO Dashboard Elite yöntemi), doğrulama getdate ile";

    public static string ProtocolTextFor(ReaderClockSyncOutcome o) =>
        o.Ipx ? IpxProtocolText : o.IpxSet && !o.IpxSetIneffective ? IpxSetProtocolText : ProtocolText;

    /// <summary>Revizyon 100: Dashboard'daki gibi Set-Date onayından sonra yeniden okumadan önce beklenen süre.</summary>
    public static readonly TimeSpan IpxSettle = TimeSpan.FromMilliseconds(200);

    /// <summary>Revizyon 107: getdate ölçümlü IP-X Set-Date'te reader onayı için beklenen en uzun süre (onay zorunlu değil).</summary>
    public static readonly TimeSpan IpxSetAckWait = TimeSpan.FromSeconds(1);

    /// <summary>Reader yerel − referans yerel: (saat dilimi katı, sapma). <paramref name="timelineMinusReference"/>: zaman çizgisi − referans (UTC).</summary>
    public static (TimeSpan Zone, TimeSpan Drift) Split(TimeSpan readerMinusTimeline, TimeSpan timelineMinusReference, TimeSpan referenceZone) =>
        ReaderClockMath.SplitZone(readerMinusTimeline + timelineMinusReference - referenceZone);

    public static async Task<ReaderClockSyncOutcome> SyncAsync(IpicoControlClient client, Task<ReferenceSample?> reference, bool usePcReference,
        TimeSpan referenceZone, TimeSpan? learnedApplyDelay, (long Lo, long Hi)? beforePrior, TimeSpan roundTripHint, ReaderClockSyncPolicy policy,
        CancellationToken ct, ReaderClockProbeSession? recent = null, TimeSpan recentAge = default, bool ipx = false, bool ipxSet = false)
    {
        var o = new ReaderClockSyncOutcome { Ipx = ipx };
        bool useIpxSet = ipx || ipxSet;
        if (recent is not null && recent.Ipx != ipx) recent = null;   // Revizyon 100: önceki ölçüm aynı yöntemle yapılmalı
        long t0 = Stopwatch.GetTimestamp();
        long mark = t0;
        void Phase(string name)
        {
            long now = Stopwatch.GetTimestamp();
            o.Phases.Add($"{name} {Stopwatch.GetElapsedTime(mark, now).TotalMilliseconds:0} ms");
            mark = now;
        }
        try
        {
            // (1) önce ölçüm — aynı bağlantıda son 60 sn içinde yapılmış gerçek ölçüm varsa (pencere açılışı / Yeniden Ölç) o kullanılır;
            // saat bu arada başka yoldan değişmediyse geçerlidir, reader sapması (varsayım 100 ppm) belirsizliğe eklenir.
            ReaderClockProbeSession before;
            TimeSpan recentDrift = TimeSpan.Zero;
            if (recent is { Bounds: not null, HasTransition: true } && recentAge >= TimeSpan.Zero && recentAge <= RecentMeasurementValidFor)
            {
                before = recent;
                recentDrift = TimeSpan.FromTicks((long)(recentAge.Ticks * ReferenceTimeline.MonoDriftPpm / 1_000_000));
                o.Phases.Add($"önce ölçüm: {recentAge.TotalSeconds:0} sn önceki doğrudan ölçüm");
            }
            else
            {
                before = new ReaderClockProbeSession(client, ipx);
                await before.TransitionAsync(beforePrior, roundTripHint, ct).ConfigureAwait(false);
                Phase("önce ölçüm");
            }
            o.Before = before;
            o.Probes.Add(before);
            int queriesBefore = before.Samples.Count;
            var refSample = await reference.ConfigureAwait(false);
            Phase("referans");
            if (refSample is null && !usePcReference)
            {
                o.Failure = "Referans saat (NTP) doğrulanmadı. İnternet yoksa bilgisayar saatini referans almayı ayrıca onaylayın (bilgisayar saati NTP ile doğrulanmamış olur).";
                return o;
            }
            o.Reference = refSample;
            o.TimelineMinusReference = refSample is null ? TimeSpan.Zero : ReferenceTimeline.TimelineMinusReference(refSample, client.BaseUtc, client.BaseTimestamp);
            o.ReferenceUncertainty = refSample is null ? TimeSpan.Zero
                : refSample.Uncertainty + ReferenceTimeline.AgeUncertainty(refSample, Stopwatch.GetTimestamp(), DateTime.UtcNow);

            var (zone, d0) = Split(before.Mid, o.TimelineMinusReference, referenceZone);
            // Saat değiştirmeden bırakma kararı ancak TAZE ölçümle verilir: önceki ölçüm "hedefte olabilir" diyorsa yeniden ölçülür.
            if (ReferenceEquals(before, recent) && CouldSkip(d0, before, policy))
            {
                before = new ReaderClockProbeSession(client, ipx);
                o.Before = before;
                o.Probes.Add(before);
                recentDrift = TimeSpan.Zero;
                long mid = recent!.Mid.Ticks, spread = recent.HalfWidth.Ticks + TimeSpan.FromMilliseconds(30).Ticks;
                await before.TransitionAsync((mid - spread, mid + spread), recent.MinRoundTrip, ct).ConfigureAwait(false);
                Phase("önce ölçüm (taze)");
                (zone, d0) = Split(before.Mid, o.TimelineMinusReference, referenceZone);
            }
            // Ek ince ayar YALNIZCA "saat değiştirilmesin" kararını değiştirebilecekse (her biri ~1 sn: bir saniye geçişi beklenir).
            int edges0 = before.Edges;
            while (before.Edges <= policy.MaxRefineEdges && CouldSkip(d0, before, policy) && Ambiguous(d0, before, policy))
            {
                await before.RefineAsync(ct).ConfigureAwait(false);
                (zone, d0) = Split(before.Mid, o.TimelineMinusReference, referenceZone);
            }
            if (before.Edges > edges0) Phase("önce ince ayar");
            o.Zone = zone;
            o.DriftBefore = d0;
            o.UncertaintyBefore = before.HalfWidth + o.ReferenceUncertainty + recentDrift;
            if (!ReferenceEquals(before, recent) || before.Samples.Count > queriesBefore) o.Commands.Add($"{GetName(ipx)} ×{before.Samples.Count}");

            // (2) zaten hedefte: saat değiştirilmez (taze ölçümle)
            if (!ReferenceEquals(before, recent) && d0.Duration() + before.HalfWidth <= policy.Target)
            {
                o.Verified = d0.Duration() + o.UncertaintyBefore.Value <= policy.Tolerance;
                o.TargetMet = d0.Duration() + o.UncertaintyBefore.Value <= policy.Target;
                o.DriftAfter = d0;
                o.UncertaintyAfter = o.UncertaintyBefore;
                return o;
            }

            // (3)–(5) setdate, yeniden ölçüm, gerekirse tek düzeltme
            TimeSpan targetShift = -o.TimelineMinusReference + referenceZone + zone;   // hedef: reader yerel = zaman çizgisi + targetShift
            TimeSpan delay = Clamp(learnedApplyDelay ?? before.MinRoundTrip);
            for (int attempt = 1; attempt <= policy.MaxSetDates; attempt++)
            {
                bool ipxSetOnly = useIpxSet && !ipx;   // Revizyon 107: ölçüm getdate, ayar IP-X
                o.ApplyDelayUsed = delay;
                long now = client.NowUtc().Ticks;
                long lead = TimeSpan.FromMilliseconds(45).Ticks;   // WaitUntilAsync'in döngüyle bekleyebilmesi için en az pay
                long s = ReaderClockProbeSession.CeilSecond(now + lead + delay.Ticks + targetShift.Ticks);
                var sLocal = new DateTime(s, DateTimeKind.Unspecified);
                var sendAt = new DateTime(s - targetShift.Ticks - delay.Ticks, DateTimeKind.Utc);
                await ReaderClockProbe.WaitUntilAsync(client, sendAt, ct).ConfigureAwait(false);
                Phase(attempt == 1 ? "saniye sınırı bekleme" : "düzeltme bekleme");
                string cmd = useIpxSet ? IpicoControlProtocol.IpxSetDateFrame(sLocal) : IpicoControlProtocol.SetDateCommand(sLocal);
                o.Commands.Add(cmd);
                o.SetDates++;
                o.Changed = true;
                if (ipxSetOnly)
                {
                    // Revizyon 107: Dashboard Elite yöntemi — tek IP-X Set-Date. Bu reader IP-X Get-Date'i yanıtlamadığından onayı da gelmeyebilir;
                    // onay yokluğu tek başına hata DEĞİLDİR: saat değişip değişmediğine bağımsız getdate yeniden ölçümü karar verir.
                    o.IpxSet = true;
                    var (ack, rejected) = await client.TrySetDateIpxAsync(sLocal, IpxSetAckWait, ct).ConfigureAwait(false);
                    Phase("IP-X Set-Date");
                    if (rejected is not null)
                    {
                        // Reader çerçeveyi açıkça reddetti: saat değişmedi — aynı denemede belgelenmiş metin setdate'e geçilir (deneme hakkı harcanmaz).
                        o.Replies.Add(rejected);
                        o.IpxSetIneffective = true;
                        useIpxSet = false;
                        attempt--;
                        continue;
                    }
                    if (ack is not null)
                    {
                        o.Replies.Add(ack);
                        o.AckReceived = true;
                    }
                    else o.Replies.Add("(IP-X Set-Date onayı gelmedi — getdate ile doğrulanacak)");
                    await Task.Delay(IpxSettle, ct).ConfigureAwait(false);
                }
                else if (ipx)
                {
                    // Revizyon 100: IPICO Dashboard sırası — Set-Date, reader onayı (ab..0001..), 200 ms bekleme, saati yeniden okuma.
                    try
                    {
                        var ack = await client.SetDateIpxAsync(sLocal, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                        o.Replies.Add(ack.Ack);
                        o.AckReceived = true;
                    }
                    catch (Exception ex) when (ex is TimeoutException or IOException)
                    {
                        o.Busy = ex is ReaderBusyException;
                        o.Failure = $"IP-X Set-Date gönderildi ({cmd}) ama reader onayı alınamadı: {ex.Message} Reader saati değişmiş olabilir; yeniden ölçülmeli.";
                        return o;
                    }
                    Phase("IP-X Set-Date");
                    await Task.Delay(IpxSettle, ct).ConfigureAwait(false);
                }
                else
                {
                    IpicoDateSample reply;
                    try
                    {
                        reply = await client.SetDateAsync(sLocal, TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is TimeoutException or IOException)
                    {
                        o.Busy = ex is ReaderBusyException;
                        o.Failure = $"setdate gönderildi ({cmd}) ama reader yanıtı alınamadı: {ex.Message} Reader saati yeniden ölçülmeli.";
                        return o;
                    }
                    o.Replies.Add(reply.Reader.Raw);
                    Phase("setdate");
                    if (reply.Reader.Local < sLocal.AddSeconds(-1) || reply.Reader.Local > sLocal.AddSeconds(3))
                    {
                        o.Failure = $"Reader yanıtı ({reply.Reader.Raw}) gönderilen tarihi ({cmd}) göstermiyor; saat değişmemiş olabilir.";
                        return o;
                    }
                }
                var after = new ReaderClockProbeSession(client, ipx);
                o.After = after;
                o.Probes.Add(after);
                long expect = targetShift.Ticks;
                long spread = TimeSpan.FromMilliseconds(attempt == 1 && learnedApplyDelay is null ? 150 : 80).Ticks;
                await after.TransitionAsync((expect - spread, expect + spread), before.MinRoundTrip, ct).ConfigureAwait(false);
                var (zone1, d1) = Split(after.Mid, o.TimelineMinusReference, referenceZone);
                if (zone1 != zone) d1 += zone1 - zone;
                while (after.Edges <= policy.MaxRefineEdges && Ambiguous(d1, after, policy))
                {
                    await after.RefineAsync(ct).ConfigureAwait(false);
                    (zone1, d1) = Split(after.Mid, o.TimelineMinusReference, referenceZone);
                    if (zone1 != zone) d1 += zone1 - zone;
                }
                Phase(attempt == 1 ? "doğrulama ölçümü" : "düzeltme doğrulaması");
                o.Commands.Add($"{GetName(ipx)} ×{after.Samples.Count}");
                o.DriftAfter = d1;
                o.UncertaintyAfter = after.HalfWidth + o.ReferenceUncertainty;
                // Reader d1 kadar geride kaldıysa saat ayarı planlanandan d1 kadar geç uygulanmıştır: gerçek işleme gecikmesi = kullanılan − d1.
                // Revizyon 107: IP-X Set-Date onaysız gönderildi ve saat yerinden oynamadıysa (fark önceki ölçümle aynı) çerçeve bu reader'da etkisizdir:
                // aynı eşitlemede belgelenmiş metin setdate'e geçilir (öğrenilen gecikme bu deneme için güncellenmez).
                bool unchanged = !o.AckReceived && d0.Duration() > policy.Target
                                 && (d1 - d0).Duration() <= before.HalfWidth + after.HalfWidth + TimeSpan.FromMilliseconds(30);
                if (ipxSetOnly && (unchanged || d1.Duration() >= TimeSpan.FromMilliseconds(500)))   // etkisiz ya da yanlış ayar → metin setdate
                {
                    o.IpxSetIneffective = true;
                    useIpxSet = false;
                    if (attempt < policy.MaxSetDates) continue;
                    break;
                }
                if (d1.Duration() < TimeSpan.FromMilliseconds(500)) o.ApplyDelayMeasured = Clamp(delay - d1);
                bool significant = d1.Duration() > policy.Ideal && d1.Duration() > after.HalfWidth;
                if (attempt < policy.MaxSetDates && significant && o.ApplyDelayMeasured is { } learned) delay = learned;
                else break;
            }
            o.Verified = o.DriftAfter!.Value.Duration() + o.UncertaintyAfter!.Value <= policy.Tolerance;
            o.TargetMet = o.DriftAfter.Value.Duration() + o.UncertaintyAfter.Value <= policy.Target;
            return o;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException)
        {
            o.Busy = ex is ReaderBusyException;
            o.Failure ??= "Reader saati okunamadı: " + ex.Message;
            return o;
        }
        finally
        {
            o.Queries = o.Probes.Where(p => !ReferenceEquals(p, recent)).Sum(p => p.Samples.Count) + o.SetDates;
            o.Duration = Stopwatch.GetElapsedTime(t0);
        }
    }

    private static string GetName(bool ipx) => ipx ? "IP-X Get-Date" : "getdate";

    /// <summary>Aynı bağlantıda bu süre içindeki doğrudan ölçüm "önce" ölçümü olarak kullanılabilir.</summary>
    public static readonly TimeSpan RecentMeasurementValidFor = TimeSpan.FromSeconds(60);

    /// <summary>Ölçüm daraltılırsa "zaten hedefte" kararı çıkabilir mi (en iyi ulaşılabilir yarı genişlikle).</summary>
    private static bool CouldSkip(TimeSpan drift, ReaderClockProbeSession probe, ReaderClockSyncPolicy policy) =>
        drift.Duration() + probe.Floor + TimeSpan.FromMilliseconds(7) <= policy.Target;

    /// <summary>Hedefin içinde / dışında olduğu ölçümle ayırt edilemiyor ve ölçüm daha daraltılabilir.</summary>
    private static bool Ambiguous(TimeSpan drift, ReaderClockProbeSession probe, ReaderClockSyncPolicy policy)
    {
        double d = drift.Duration().TotalMilliseconds, h = probe.HalfWidth.TotalMilliseconds, t = policy.Target.TotalMilliseconds;
        bool undecided = d - h <= t && d + h > t;
        return undecided && probe.HalfWidth > probe.Floor + TimeSpan.FromMilliseconds(3);
    }

    private static TimeSpan Clamp(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t > TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : t;
}
