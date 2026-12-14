using Timing.Clock;
using Timing.Protocol;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 79: Tüm Reader Dashboard verisi — YALNIZCA okur. Açık yarışın reader kayıtlarından (sayı sabit değil) reader başına kart üretir;
/// mevcut bağlantıların sayaçları, ortak durum ışığı (<see cref="GetReaderLight"/>, READER RENK STANDARDI) ve saat ölçümü (<see cref="GetReaderClock"/>)
/// kullanılır. Yeni TCP bağlantısı açılmaz, reader'a komut gönderilmez, veritabanı sorgusu yapılmaz (son 1 dakika sayaçtan). Dosyadan içe aktarılmış
/// geçmiş kaynaklar canlı reader kartı olarak gösterilmez, yalnızca sayılır; yarıştan kaldırılmış reader'lar gösterilmez.
/// </summary>
public sealed partial class EventRuntime
{
    public ReaderDashboardSnapshot GetReaderDashboard(ReaderRateTracker rates)
    {
        bool sim = DataClass == DataClass.Sim;
        var nowUtc = DateTime.UtcNow;
        var removed = RemovedReaderIds();
        string? blocker = sim ? null : ClockChangeBlocker();
        bool hasReference = ReferenceClock?.Current is not null;
        var reference = ReferenceClock?.Current;
        DateTime? ntpNow = reference is { } rf ? DateTime.SpecifyKind(nowUtc - rf.PcOffset + ReferenceZone.GetUtcOffset(nowUtc), DateTimeKind.Unspecified) : null;
        var raceCache = new Dictionary<(int Point, int Race), string>();
        var cards = new List<ReaderCard>();
        int files = 0;
        foreach (var r in Readers)
        {
            var c = r.Config;
            if (!sim && IsFileReader(c))
            {
                files++;
                continue;
            }
            if (removed.Contains(c.Id)) continue;
            var light = GetReaderLight(r);
            bool local = r.State == ConnectionState.Connected;
            bool main = IsMainMachineDevice(c);
            var origin = sim ? ReaderCardOrigin.Simulation
                : main ? ReaderCardOrigin.MainMachine
                : c.DeviceId is { } did && did.StartsWith(DeviceInventory.CentralPrefix, StringComparison.OrdinalIgnoreCase) ? ReaderCardOrigin.FieldAgent
                : ReaderCardOrigin.FieldComputer;
            var point = Engine.Points.FirstOrDefault(p => p.Id == c.PointId);
            if (!raceCache.TryGetValue((c.PointId, c.RaceId), out string? races))
            {
                bool startFinish = point is not null && IsStartFinishPoint(point.Id);
                var usedBy = (c.RaceId == 0 || startFinish) && point is not null ? RacesUsingPoint(point.Id) : [];
                races = usedBy.Count > 0 ? string.Join(", ", usedBy)
                    : c.RaceId == 0 ? "Tüm mesafeler" : Engine.Races.FirstOrDefault(x => x.Id == c.RaceId)?.Name ?? "?";
                raceCache[(c.PointId, c.RaceId)] = races;
            }
            // Uzak (saha bilgisayarı) reader'ın chip verisi bu bilgisayara gelmiyorsa sayaç bilinmez: 0 gösterilmez, "—".
            bool countsKnown = sim || main || local || r.TagReads > 0;
            long? total = countsKnown ? r.TagReads : null;
            long? minute = null;
            var coverage = TimeSpan.Zero;
            if (total is long t) (minute, coverage) = rates.Observe(c.Id, t, nowUtc);
            // Saat: bu bilgisayarın kendi ölçümü (canlı okuma / doğrudan getdate). Uzak reader'ın saat bilgisi Agent'tan gelmez.
            var clock = GetReaderClock(r);
            bool clockKnown = sim || local || DirectClockOf(c.Id) is not null;
            DateTime? readerNow = clockKnown ? clock.ReaderClockNow : null;
            string clockText = clockKnown ? ClockText(clock) : "—";
            bool canSync = false;
            string? syncBlocker = null;
            if (light.Color == ReaderLightColor.Red && !sim)
            {
                syncBlocker = blocker
                    ?? (!local ? "Bu bilgisayar reader'a bağlı değil (saha bilgisayarındaki reader'ın saati uzaktan eşitlenmez)."
                        : !hasReference ? "NTP referans saatine ulaşılamadı."
                        : KnownHost(c) is null || HasNoAddress(c) ? "Reader IP adresi tanımlı değil."
                        : null);
                canSync = syncBlocker is null;
            }
            cards.Add(new ReaderCard(c.Id, c.Name, point is null ? "?" : PointRoleName(point), races, ComputerDisplayName(c),
                sim ? null : KnownHost(c), origin, light, local, readerNow, ntpNow, clockText, total, r.LastTagId, r.LastTagReaderTime, r.LastTagPcUtc,
                minute, coverage, Transferred: null, PendingTransfer: null, canSync, syncBlocker));
        }
        rates.Keep(cards.Select(x => x.ReaderId));
        return new ReaderDashboardSnapshot(cards, ReaderDashboardSummary.Of(cards, files), nowUtc);
    }
}
