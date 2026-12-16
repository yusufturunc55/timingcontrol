using System.Globalization;
using System.Net;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 54: "Reader Ekle" sonucu.</summary>
/// <param name="Created">Yeni reader kaydı açıldı (false = aynı cihazın kaydı yeniden kullanıldı; mükerrer kayıt açılmaz).</param>
public sealed record DirectReaderResult(ReaderRuntime Reader, bool Created, string Message);

/// <summary>Revizyon 54: reader kaldırmanın etkisi (yalnızca okur).</summary>
public sealed record ReaderRemovalImpact(ReaderRuntime Reader, string PointName, IReadOnlyList<string> Races, long RawReads, bool Connected);

/// <summary>Revizyon 54: cihaz komutu (temizleme / saat ayarı) sonucu. <see cref="Done"/> yalnızca komut gerçekten uygulanıp doğrulandıysa true.</summary>
public sealed record ReaderCommandResult(bool Done, string Message);

/// <summary>Revizyon 54: "Reader Ekle" penceresindeki ölçüm noktası seçeneği.</summary>
public sealed record ReaderPointChoice(int PointId, string Text, bool SharedStartFinish);

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 54: kaldırılmış (yarıştan çıkarılmış) reader kayıtları — ham okuması olduğu için kayıt silinmeyen cihazlar (meta).</summary>
    public const string RemovedReadersKey = "readers_removed_r54";

    /// <summary>Revizyon 54: uygulama genelindeki referans saat (masaüstü ayarlar). Yoksa hiçbir reader yeşil olmaz.</summary>
    public ReferenceClock? ReferenceClock { get; set; }

    /// <summary>Revizyon 54: kabul edilebilir reader saat farkı (Ayarlar; varsayılan 500 ms).</summary>
    public TimeSpan ClockTolerance { get; set; } = ClockSyncTracker.Tolerance;

    /// <summary>Revizyon 54: referans saat dilimi (Türkiye; Ayarlar'da saat dilimi seçiliyse o).</summary>
    public TimeZoneInfo ReferenceZone { get; set; } = TurkeyZone();

    public static TimeZoneInfo TurkeyZone() => ReaderClockMath.TurkeyZone();

    // ===================================================================== saat ve durum ışığı

    /// <summary>Revizyon 54: reader saatinin referans saate göre durumu (yalnızca ölçer; reader'a komut gönderilmez, okuma zamanları değişmez).</summary>
    public ReaderClockReport GetReaderClock(ReaderRuntime reader)
    {
        // Revizyon 63: taze doğrudan ölçüm (getdate) varsa esas alınır; yoksa canlı chip okumalarından pasif tahmin.
        if (DataClass == DataClass.Real && DirectClockOf(reader.Config.Id) is { } direct) return ReportFor(direct);
        var (samples, offset) = _clock.Estimate(reader.Config.Id);
        // Revizyon 71: eski ölçümle yeşil gösterilmez — son canlı okuması bu süreden eski reader'ın pasif tahmini kullanılmaz.
        if (reader.LastTagPcUtc is { } seen && DateTime.UtcNow - seen > Clock.DirectClockValidFor) (samples, offset) = (0, null);
        var reference = ReferenceClock?.Current;
        string referenceText = ReferenceClock?.StatusText ?? "Referans saat kaynağı yok (NTP ölçümü yapılmadı).";
        var utc = DateTime.UtcNow;
        return ReaderClockMath.Compute(offset, samples, reference, referenceText, TimeZoneInfo.Local.GetUtcOffset(utc), ReferenceZone.GetUtcOffset(utc), ClockTolerance, utc);
    }

    /// <summary>
    /// Revizyon 54 / 71: ortak durum ışığı (READER RENK STANDARDI, <see cref="ReaderStatusStandard"/>: siyah / kırmızı / yeşil) — ana ekran kartları, sağ panel, Reader Yönetimi, Reader Dashboard ve kurulum bağlantı kontrolü bunu kullanır.
    /// Yeşil yalnızca bağlantı açık + referans saat doğrulanmış + reader farkı tolerans içinde. Bağlı olmak tek başına yeşil DEĞİLDİR.
    /// </summary>
    public ReaderLight GetReaderLight(ReaderRuntime reader)
    {
        var c = reader.Config;
        bool sim = DataClass == DataClass.Sim;
        ReaderLight L(bool connected, bool clockOk, string text, string detail) => new(ReaderStatusStandard.Decide(connected, clockOk), text, detail);
        if (!sim && IsFileReader(c)) return L(false, false, "Dosya kaynağı", "Ham veri dosyasından okundu; cihaz bağlantısı yok.");
        if (IsRemovedReader(c.Id)) return L(false, false, "Kaldırıldı", "Reader yarıştan kaldırıldı; geçmiş okumaları korunuyor.");
        // Revizyon 71: saha bilgisayarındaki (YBT Agent) reader'ın GÜNCEL merkezi durumu — bütün uygulamalar aynı rengi gösterir. Ana makineye bağlı
        // reader merkezi sunucuya bağımlı değildir; güncel merkezi bildirim yoksa yalnızca bu programın kendi bağlantısı esas alınır.
        if (!sim && !IsMainMachineDevice(c) && RemoteReaderStatus?.Invoke(c.DeviceId) is { } remote) return remote;
        if (!sim && HasNoAddress(c)) return L(false, false, "IP yok", "Reader IP adresi tanımlanmadı; bağlantı kurulmadı.");
        switch (reader.State)
        {
            case ConnectionState.Connecting:
            case ConnectionState.Reconnecting:
                return L(false, false, "Bağlanıyor", "Bağlantı henüz kurulmadı" + (reader.Detail is { Length: > 0 } d ? $" ({d})" : "") + ".");
            case ConnectionState.Disconnected:
                return L(false, false, "Bağlı değil", reader.LastError ?? "Reader bağlı değil.");
        }
        if (sim) return L(true, false, "Sanal", "Simülasyon reader'ı: gerçek cihaz değil, saat referansla doğrulanmaz.");
        var clock = GetReaderClock(reader);
        // Revizyon 99: Client / Agent ile aynı ayrım — "zaman eşit değil" (gerçek uyuşmazlık) ile "zaman doğrulanamadı" (sınırda / referans yok).
        string text = clock.Verdict switch
        {
            Timing.Clock.ClockVerdict.Equal => "Bağlı · saat doğru",
            Timing.Clock.ClockVerdict.NotEqual => "Bağlı · zaman eşit değil",
            _ => "Bağlı · zaman doğrulanamadı",
        };
        // Revizyon 106: kontrol portunda başka program görüldüyse metne eklenir (renk DEĞİŞMEZ — renk yalnızca bağlantı + saat kararı).
        if (ForeignControlOf(reader) is { } foreign) return L(true, clock.Verified, text + " · başka program bağlı olabilir", foreign.Text + " " + clock.Reason);
        return L(true, clock.Verified, text, clock.Reason);
    }

    /// <summary>
    /// Revizyon 106: bu programın kontrol bağlantısında son 10 dk içinde başka bir programın saat sorgusu yanıtı görüldü mü (iPicoWiz, IPICO Dashboard,
    /// başka bir YBT / Agent). Yalnızca okur; reader'a komut gönderilmez. Kontrol bağlantısı yoksa (saat hiç ölçülmediyse) bilinemez → null.
    /// </summary>
    public Timing.Clock.ForeignControlActivity? ForeignControlOf(ReaderRuntime reader) =>
        DataClass == DataClass.Sim || _clockService is null ? null : Clock.ForeignActivityOf(TargetOf(reader.Config));

    /// <summary>Revizyon 71: merkezi sunucunun bildirdiği GÜNCEL reader durumu (DeviceId → ışık; güncel bilgi yoksa null). Masaüstü bağlar.</summary>
    public Func<string, ReaderLight?>? RemoteReaderStatus { get; set; }

    // ===================================================================== ortak Start / Finish → ana makine

    /// <summary>
    /// Revizyon 54: nokta, "Start / Finish Aynı Yer" mesafelerinin ana makinedeki ortak noktası mı (ana Finish, ortak işaretli mesafe var, noktada
    /// ana makine dışında bilgisayar yok). Bu noktanın reader'ı ana ekrandan doğrudan IP ile bağlanır; kurulumda bilgisayar / reader seçimi istenmez.
    /// </summary>
    public bool IsMainDirectPoint(int pointId)
    {
        if (MainFinish is not { } main || main.Id != pointId) return false;
        if (!Engine.Races.Any(r => r.Layout == StartFinishLayout.Shared && FinishOf(r.Id)?.Id == pointId)) return false;
        var links = ComputerPointLinks();
        bool otherComputer = Db.GetComputers().Any(c => c.Role != 0 && (c.PointId == pointId || links.Contains((c.Id, pointId))));
        bool otherReader = Readers.Any(r => r.Config.PointId == pointId && !IsFileReader(r.Config) && ComputerKey(r.Config).Length > 0);
        return !otherComputer && !otherReader;
    }

    /// <summary>Revizyon 54: "Reader Ekle" için varsayılan nokta — ortak Start / Finish (ana makine) varsa o, yoksa ana Finish.</summary>
    public int? DefaultReaderPointId() =>
        GetSharedStartFinishGroups().FirstOrDefault(g => g.IsMainFinish)?.Point.Id ?? MainFinish?.Id;

    /// <summary>Revizyon 54: "Reader Ekle" ölçüm noktası seçenekleri — parkurlarda kullanılan fiziksel noktalar (bir kez), kullanan mesafelerle.</summary>
    public IReadOnlyList<ReaderPointChoice> ReaderPointChoices()
    {
        var groups = GetSharedStartFinishGroups();
        var used = Engine.Races.SelectMany(r => GetCourse(r.Id).Points.Select(e => e.Point)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
        if (MainFinish is { } mf && used.All(p => p.Id != mf.Id)) used.Insert(0, mf);
        return [.. used.OrderBy(p => p.Id == DefaultReaderPointId() ? 0 : 1).ThenBy(p => p.Kind switch { PointKind.Start => 0, PointKind.Checkpoint => 1, _ => 2 }).ThenBy(p => p.SortOrder)
            .Select(p =>
            {
                var g = groups.FirstOrDefault(x => x.Point.Id == p.Id);
                var races = RacesUsingPoint(p.Id);
                string text = g is not null
                    ? $"Ortak Start / Finish · {p.Name} ({string.Join(", ", g.Races.Select(r => r.Name))})"
                    : $"{KindLabel(p.Kind)} · {p.Name}" + (races.Count > 0 ? $" ({string.Join(", ", races)})" : "");
                return new ReaderPointChoice(p.Id, text, g is not null);
            })];
    }

    /// <summary>
    /// Revizyon 54: ana makineye Ethernet ile bağlı reader'ı IP adresiyle ekler ve bağlanır (mevcut TCP okuma altyapısı; reader'a komut GÖNDERİLMEZ).
    /// Bilgisayar adı / IP'si sorulmaz (ana makine). Aynı cihaz (ana makinede aynı IP:port) zaten kayıtlıysa yeni kayıt açılmaz: aynı noktadaysa o kayıt
    /// bağlanır, başka noktadaysa reddedilir. Noktada ana makinenin IP'siz (envanter) reader kaydı varsa adres ona yazılır. Ortak Start / Finish
    /// noktası tek fiziksel nokta olduğundan reader onu kullanan bütün mesafelere kendiliğinden uygulanır.
    /// </summary>
    public DirectReaderResult AddDirectReader(string host, int port, int pointId, bool connect = true)
    {
        EnsureWritable();
        host = host.Trim();
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId) ?? throw new ArgumentException("Ölçüm noktası seçin.");
        if (DataClass == DataClass.Real && !IPAddress.TryParse(host, out _)) throw new ArgumentException("Geçerli bir reader IP adresi girin (ör. 192.168.1.10).");
        if (port is < 1 or > 65535) throw new ArgumentException("Port 1 ile 65535 arasında olmalı.");
        bool mainFinish = pointId == MainFinish?.Id;

        ReaderRuntime? reuse = null;
        string how;
        if (DataClass == DataClass.Real
            && Readers.FirstOrDefault(r => !IsFileReader(r.Config) && ComputerKey(r.Config).Length == 0
                                           && string.Equals(r.Config.Host.Trim(), host, StringComparison.OrdinalIgnoreCase) && r.Config.Port == port) is { } same)
        {
            if (same.Config.PointId != pointId)
            {
                throw new ArgumentException($"{host}:{port} adresli reader (\"{same.Config.Name}\") ana makinede \"{PointNameOf(same.Config.PointId)}\" noktasında kayıtlı. " +
                                            "Aynı cihaz için ikinci kayıt açılmaz; önce o kaydı kaldırın.");
            }
            reuse = same;
            how = "aynı cihazın kaydı kullanıldı (mükerrer kayıt açılmadı)";
        }
        else if (Readers.FirstOrDefault(r => r.Config.PointId == pointId && !IsFileReader(r.Config) && ComputerKey(r.Config).Length == 0
                                             && HasNoAddress(r.Config) && r.Session is null && !IsRemovedReader(r.Config.Id)) is { } blank)
        {
            reuse = SaveReader(blank.Config with { Host = host, Port = port });
            how = "IP adresi noktadaki adressiz reader kaydına yazıldı";
        }
        else
        {
            string pcName = "";
            string pcIp = "";
            if (!mainFinish)
            {
                // Ana Finish dışındaki noktada ana makine kayıtlı bilgisayar olarak noktaya bağlanır (Revizyon 44 kuralı: TP / Start reader'ının bilgisayarı var).
                var record = Db.GetComputers().FirstOrDefault(c => c.Role == 0);
                var info = record is null
                    ? SaveComputer(new ComputerRecord(0, MainMachineName, "", "", 0, pointId))
                    : GetComputers().First(c => c.Stored && c.Id == record.Id);
                if (record is not null && record.PointId != pointId)
                {
                    var links = ComputerPointLinks();
                    if (links.Add((info.Id, pointId))) SaveComputerPointLinks(links);
                }
                pcName = info.Name;
                pcIp = info.Ip;
            }
            reuse = SaveReader(new ReaderConfig(0, SuggestReaderName(pointId), host, port, pointId, true, ComputerName: pcName, ComputerIp: pcIp));
            how = "yeni reader kaydı";
        }

        bool created = how == "yeni reader kaydı";
        if (IsRemovedReader(reuse.Config.Id) || !reuse.Config.Enabled)
        {
            SetRemovedReader(reuse.Config.Id, false);
            reuse = SaveReader(reuse.Config with { Enabled = true });
        }
        var races = RacesUsingPoint(pointId);
        string message = $"Reader Ekle: {reuse.Config.Name} ({reuse.Config.Host}:{reuse.Config.Port}) → \"{point.Name}\" (Ana Makine) — {how}" +
                         (races.Count > 0 ? $"; kullanan mesafeler: {string.Join(", ", races)}" : "") + ".";
        _log.Info(message);
        if (connect) Connect(reuse.Config.Id);
        StructureChanged?.Invoke();
        return new DirectReaderResult(reuse, created, message);
    }

    private string PointNameOf(int pointId) => Engine.Points.FirstOrDefault(p => p.Id == pointId)?.Name ?? "?";

    // ===================================================================== kaldırma

    private HashSet<int> RemovedReaderIds()
    {
        if (Db.GetSetting(RemovedReadersKey) is not { Length: > 0 } json) return [];
        try
        {
            return [.. JsonSerializer.Deserialize<int[]>(json) ?? []];
        }
        catch (JsonException ex)
        {
            _log.Error("Kaldırılmış reader listesi okunamadı (readers_removed_r54); reader kayıtları değişmedi.", ex);
            return [];
        }
    }

    public bool IsRemovedReader(int readerId) => RemovedReaderIds().Contains(readerId);

    private void SetRemovedReader(int readerId, bool removed)
    {
        var set = RemovedReaderIds();
        if (removed ? set.Add(readerId) : set.Remove(readerId)) Db.SetSetting(RemovedReadersKey, JsonSerializer.Serialize(set.Order().ToArray()));
    }

    /// <summary>Revizyon 54 / 55: ana ekran kartlarındaki reader'lar — yalnızca ana makineye doğrudan bağlı olanlar (saha bilgisayarı / uzak nokta Reader Yönetimi'nde) — gerçek (dosya olmayan), kaldırılmamış cihaz kayıtları; her fiziksel cihaz bir kez.</summary>
    public IReadOnlyList<ReaderRuntime> CardReaders()
    {
        var removed = RemovedReaderIds();
        return [.. Readers.Where(r => (DataClass == DataClass.Sim || !IsFileReader(r.Config)) && !removed.Contains(r.Config.Id) && (r.Config.Enabled || r.Session is not null)
                                   && IsMainMachineDevice(r.Config))   // Revizyon 55: yalnızca ana makineye doğrudan bağlı cihazlar
            .OrderBy(r => r.Config.PointId == MainFinish?.Id ? 0 : 1).ThenBy(r => r.Config.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public ReaderRemovalImpact GetReaderRemovalImpact(int readerId)
    {
        var r = Readers.FirstOrDefault(x => x.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        return new ReaderRemovalImpact(r, PointNameOf(r.Config.PointId), RacesUsingPoint(r.Config.PointId), Db.CountTagReadsForReader(readerId), r.Session is not null);
    }

    /// <summary>
    /// Revizyon 54: reader'ı yarıştan kaldırır — bağlantı kesilir, aktif ataması kalkar. Ham okuması yoksa kayıt silinir; varsa kayıt (ve okumaların
    /// noktası) KORUNUR, yalnızca devre dışı / kaldırılmış işaretlenir (ham okumalar, dereceler, işlem geçmişi değişmez). Cihaz envanteri değişmez.
    /// </summary>
    public async Task<string> RemoveReaderFromRaceAsync(int readerId)
    {
        EnsureWritable();
        var impact = GetReaderRemovalImpact(readerId);
        if (impact.Connected) await DisconnectAsync(readerId).ConfigureAwait(false);
        var c = impact.Reader.Config;
        string message;
        if (impact.RawReads == 0 && DeleteReader(readerId))
        {
            message = $"Reader kaldırıldı: {c.Name} ({c.Host}:{c.Port}, {impact.PointName}) — ham okuması yoktu, kayıt silindi.";
        }
        else
        {
            SaveReader(c with { Enabled = false });
            SetRemovedReader(readerId, true);
            message = $"Reader yarıştan kaldırıldı: {c.Name} ({c.Host}:{c.Port}, {impact.PointName}) — {impact.RawReads:N0} ham okuma ve sonuçlar korundu; " +
                      "kayıt devre dışı, yeniden bağlanmaz.";
        }
        _log.Info(message + (impact.Races.Count > 0 ? $" Etkilenen mesafeler: {string.Join(", ", impact.Races)}." : "") + " Cihaz envanteri değişmedi.");
        StructureChanged?.Invoke();
        return message;
    }

    // ===================================================================== cihaz komutları

    /// <summary>
    /// Revizyon 54 / 63: reader hafızasını temizleme (<c>clear_history</c>) YBT'den GÖNDERİLMEZ (yarış verisi güvenliği; kullanıcı istemedi).
    /// Saat: Revizyon 63'ten beri IPICO kılavuzunda belgelenmiş <c>getdate</c> / <c>setdate</c> ile 9999 kontrol portundan
    /// (<see cref="MeasureReaderClockAsync"/>, <see cref="SyncReaderClockAsync"/>); başarı yalnızca yeniden ölçümle doğrulanınca gösterilir.
    /// </summary>
    public static class ReaderCommands
    {
        public static bool ClearSupported => false;
        public static bool SetClockSupported => true;

        public const string ClearReason = "Reader hafızasını temizleme komutu YBT'den gönderilmez (yarış verisi güvenliği). " +
                                          "Bu işlem pasif: cihazdaki kayıtlar silinmez, YBT'deki ham kayıtlar ve sonuçlar da değişmez.";
    }

    /// <summary>Revizyon 54: "Reader'ı Temizle" — komut gönderilmez; istek kayıt altına alınır.</summary>
    public ReaderCommandResult ClearReaderMemory(int readerId)
    {
        var r = Readers.FirstOrDefault(x => x.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        _log.Warn($"Reader'ı Temizle istendi: {r.Config.Name} — UYGULANMADI. {ReaderCommands.ClearReason}");
        return new ReaderCommandResult(false, ReaderCommands.ClearReason);
    }

    public static string ClockText(ReaderClockReport c) =>
        c.Drift is TimeSpan d
            ? $"reader − Türkiye saati {ReferenceClock.Ms(d)}" + (c.ZoneShift != TimeSpan.Zero ? $" (+ saat dilimi {ReaderClockMath.ZoneText(c.ZoneShift)})" : "") + $", ±{c.Uncertainty.TotalMilliseconds:0} ms"
            : c.ReaderVsPc is TimeSpan p ? $"reader − bilgisayar {ReferenceClock.Ms(p)} (referans doğrulanmadı)" : "reader saati ölçülmedi";

    /// <summary>Revizyon 54: Ayarlar penceresi bilgileri (yalnızca okur; desteklenmeyen ayar gösterilmez).</summary>
    public IReadOnlyList<(string Label, string Value)> GetReaderDetails(ReaderRuntime r)
    {
        var c = r.Config;
        var light = GetReaderLight(r);
        var clock = GetReaderClock(r);
        string pc = ComputerKey(c).Length == 0 ? MainMachineName : c.ComputerName;
        var races = RacesUsingPoint(c.PointId);
        static string T(DateTime? t) => t is DateTime x ? x.ToString("dd.MM.yyyy HH:mm:ss.fff", CultureInfo.InvariantCulture) : "—";
        return
        [
            ("Reader adı", c.Name),
            ("IP adresi", KnownHost(c) ?? "—"),
            ("Port", KnownPort(c)?.ToString(CultureInfo.InvariantCulture) ?? "—"),
            ("Bağlı olduğu bilgisayar", pc),
            ("Ölçüm noktası", PointNameOf(c.PointId) + (GetSharedStartFinishGroups().Any(g => g.Point.Id == c.PointId) ? " (Ortak Start / Finish)" : "")),
            ("Kullanan mesafeler", races.Count > 0 ? string.Join(", ", races) : "—"),
            ("Reader saati", clock.ReaderClockNow is { } rn
                ? T(rn) + (clock.Direct ? $" — doğrudan ölçüm (getdate, {clock.Samples} sorgu)" : $" — tahmini, {clock.Samples} canlı okumadan")
                : "ölçülmedi (Zamanı Eşitle penceresi reader'a getdate sorgusu gönderir)"),
            ("Referans saat (Türkiye)", clock.ReferenceNow is { } fn ? T(fn) : "doğrulanmadı"),
            ("Saat farkı", clock.Drift is TimeSpan d ? $"{ReferenceClock.Ms(d)} (±{clock.Uncertainty.TotalMilliseconds:0} ms)" + (clock.ZoneShift != TimeSpan.Zero ? $"; saat dilimi farkı {ReaderClockMath.ZoneText(clock.ZoneShift)}" : "") : "—"),
            ("Tolerans", $"±{ClockTolerance.TotalMilliseconds:0} ms"),
            ("Bağlantı durumu", light.Text + " — " + light.Detail),
            ("Cihaz / firmware", "Model / firmware sorgu komutu belgelenmemiş; Zamanı Eşitle 9999 portunda \"help\" listesini denetler."),
            ("Referans kaynağı", clock.ReferenceText),
        ];
    }
}
