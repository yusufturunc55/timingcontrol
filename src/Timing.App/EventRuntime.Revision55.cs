using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 55: cihazların ekranlarda gösterimi (yalnızca okur; kayıt, bağlantı, parkur ve sonuç hesabı değişmez).
/// <list type="bullet">
/// <item>Ortak Start / Finish: bir noktanın "Start / Finish" gösterilmesi YALNIZCA sonuç motorunun parkur yuvalarından doğrulanır — en az bir mesafenin
/// parkurunda bu nokta hem Start hem Finish rolündedir (<see cref="RaceEngine.GetCourseSlots"/>). Ad değiştirilmez, ikinci reader kaydı yoktur.</item>
/// <item>Ana makine cihazı: bilgisayar anahtarı ana makine olan reader (ana makinenin adı / ana bilgisayar kaydı ya da — eski kural — ana Finish'te
/// bilgisayar adı boş). Saha bilgisayarına bağlı reader (uzak Finish dahil) ana makine cihazı DEĞİLDİR.</item>
/// </list>
/// </summary>
public sealed partial class EventRuntime
{
    /// <summary>Ortak Start / Finish noktasının görünen adı.</summary>
    public const string StartFinishLabel = "Start / Finish";

    /// <summary>
    /// Revizyon 55: <paramref name="pointId"/> noktasını parkurunda hem Start hem Finish olarak kullanan mesafeler (motorun yuvalarından; ortak halı).
    /// Boşsa nokta ortak Start / Finish değildir.
    /// </summary>
    public IReadOnlyList<Race> StartFinishRacesAt(int pointId) =>
        [.. Engine.Races.Where(r =>
        {
            var slots = Engine.GetCourseSlots(r.Id);
            return slots.Any(s => s.Role == PointKind.Start && s.Point.Id == pointId) && slots.Any(s => s.Role == PointKind.Finish && s.Point.Id == pointId);
        })];

    /// <summary>Nokta en az bir mesafede hem Start hem Finish görevinde mi (motor parkur yuvalarıyla doğrulanır).</summary>
    public bool IsStartFinishPoint(int pointId) => StartFinishRacesAt(pointId).Count > 0;

    /// <summary>Noktanın cihaz ekranlarındaki adı: ortak Start / Finish ise "Start / Finish", değilse noktanın kendi adı.</summary>
    public string PointRoleName(TimingPoint point) => IsStartFinishPoint(point.Id) ? StartFinishLabel : point.Name;

    /// <summary>
    /// Revizyon 55: reader ana makineye doğrudan bağlı mı. Bilgisayar adı ana makinenin adıysa evet; ad boşsa yalnızca ana Finish'te (Revizyon 31 kuralı).
    /// Saha bilgisayarına bağlı reader — ana Finish'te olsa bile (uzak Finish) — hayır. Dosya kaynağı ayrıca süzülür (<see cref="IsFileReader"/>).
    /// </summary>
    public bool IsMainMachineDevice(ReaderConfig c) =>
        ComputerKey(c).Length == 0 && (c.ComputerName.Trim().Length > 0 || IsMainMachineReader(c));

    /// <summary>Reader'ın gerçekten bağlı olduğu bilgisayarın görünen adı ("Ana Makine" ya da kayıtlı saha bilgisayarı; bilinmiyorsa boş).</summary>
    public string ComputerDisplayName(ReaderConfig c) => IsMainMachineDevice(c) ? MainMachineName : c.ComputerName.Trim();

    /// <summary>
    /// Revizyon 55: noktadaki cihazların ortak ışığı (sol panel nokta satırı). Noktada gerçek cihaz yoksa siyah (bağlantı yok); varsa EN KÖTÜ ışık — yeşil yalnızca hepsi yeşilse (Revizyon 71)
    /// (<see cref="GetReaderLight"/> — ana ekran kartları, Reader Yönetimi ve Dashboard ile aynı kural). Kaldırılmış reader sayılmaz.
    /// </summary>
    public ReaderLight GetPointLight(int pointId)
    {
        var removed = RemovedReaderIds();
        var devices = Readers.Where(r => r.Config.PointId == pointId && !removed.Contains(r.Config.Id) && r.Config.Enabled
                                         && (DataClass == Timing.Protocol.DataClass.Sim || !IsFileReader(r.Config))).ToList();
        if (devices.Count == 0) return new ReaderLight(ReaderLightColor.Black, "Reader yok", "Bu noktaya bağlı reader yok.");
        return devices.Select(GetReaderLight).OrderBy(l => l.Color).First();
    }
}
