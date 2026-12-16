using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 71: yarışın merkezi sunucudaki kalıcı kimliği ve aktarılacak tanımı (mesafeler + kontrol noktaları). Aktarım tek başına hiçbir saha
/// bilgisayarının görevini DEĞİŞTİRMEZ; yarış yalnızca Web Admin'de yetkili yöneticinin etkinleştirmesiyle göreve dönüşür. Yarış verisi (sporcu,
/// okuma, sonuç) aktarılmaz; motor / parkur / okumalar değişmez (yalnızca meta <c>central_race_uid</c> yazılır).
/// </summary>
public sealed partial class EventRuntime
{
    private const string CentralRaceUidKey = "central_race_uid";

    /// <summary>Daha önce aktarıldıysa yarışın merkezi kimliği; aktarılmadıysa null.</summary>
    public string? CentralRaceUid => Db.GetSetting(CentralRaceUidKey) is { Length: > 0 } s ? s : null;

    /// <summary>Resmi start verilmiş ve sonuçlar kesinleşmemiş mi (merkezi "yarış sürüyor" bildirimi).</summary>
    public bool OfficialStartRunning => !ResultsFinal && (Engine.Races.Any(r => r.GunTime is not null) || Groups.Any(g => g.GunTime is not null));

    /// <summary>Aktarılacak yarış tanımı; aktarılamazsa <c>Problem</c> dolu. Kimlik ilk aktarımda üretilir ve yarış dosyasında saklanır.</summary>
    public (string? Uid, CentralRaceUpload? Body, string? Problem) BuildCentralUpload()
    {
        if (DataClass != Timing.Protocol.DataClass.Real) return (null, null, "Simülasyon yarışı merkezi sunucuya aktarılmaz.");
        if (Engine.Races.Count == 0) return (null, null, "Yarışta mesafe yok; önce yarış kurulumunu tamamlayın.");
        string? uid = CentralRaceUid;
        if (uid is null)
        {
            if (ReadOnly) return (null, null, "Yarış salt okunur açık; merkezi kimlik kaydedilemez.");
            uid = Guid.NewGuid().ToString("D");
            Db.SetSetting(CentralRaceUidKey, uid);
        }
        return (uid, CentralUploadOf(uid), null);
    }

    /// <summary>Verilen kimlikle yarış tanımı (hiçbir şey yazmaz).</summary>
    private CentralRaceUpload CentralUploadOf(string uid)
    {
        var distances = new List<CentralDistanceUpload>();
        foreach (var race in Engine.Races)
        {
            var rows = GetCourseRows(race.Id);
            var shared = rows.Where(r => r.SharedMat).Select(r => r.Point.Id).ToHashSet();
            distances.Add(new($"{uid}/d{race.Id}", race.Name, Math.Max(0, race.DistanceM), [.. rows.Select(r => new CentralPointUpload(
                $"{uid}/p{r.Point.Id}",
                shared.Contains(r.Point.Id) ? "Start / Finish" : r.Point.Name,
                r.Role switch { PointKind.Start => "start", PointKind.Finish => "finish", _ => "checkpoint" },
                Math.Max(0, r.DistanceM)))])
            {
                SharedStartFinish = race.Layout == StartFinishLayout.Shared,
                OfficialStart = race.GunTime?.ToString("yyyy-MM-ddTHH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture),
                MinLapSeconds = Math.Max(0, race.MinLapSeconds),   // Revizyon 103
            });
        }
        return new(Name, EventDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "", Organization, distances);
    }

    /// <summary>Bu programın kendi bağlandığı, merkezi envanterde kayıtlı reader'ların şimdiki durumu (Web Admin aynı rengi göstersin diye).</summary>
    public IReadOnlyList<CentralReaderReport> CentralReaderReports()
    {
        if (DataClass != Timing.Protocol.DataClass.Real) return [];
        var list = new List<CentralReaderReport>();
        foreach (var r in Readers)
        {
            var c = r.Config;
            if (!c.DeviceId.StartsWith(DeviceInventory.CentralPrefix, StringComparison.OrdinalIgnoreCase) || IsRemovedReader(c.Id)) continue;
            bool connected = r.State is not (ConnectionState.Connecting or ConnectionState.Reconnecting or ConnectionState.Disconnected);
            // Saha bilgisayarındaki reader'ı o bilgisayarın Agent'ı bildirir; YBT.exe yalnızca kendi bağlantısını bildirir.
            if (!connected && !IsMainMachineDevice(c)) continue;
            var clock = connected ? GetReaderClock(r) : null;
            list.Add(new(c.DeviceId[DeviceInventory.CentralPrefix.Length..], connected, clock is { Verified: true }, clock?.Drift?.TotalMilliseconds,
                clock is { ReaderVsPc: not null } ? clock.Uncertainty.TotalMilliseconds : null, clock?.Reason ?? "Reader bağlı değil."));
        }
        return list;
    }
}
