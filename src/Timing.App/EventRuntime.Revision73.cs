using System.Security.Cryptography;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 73: yarışın en son başarıyla gönderilmiş hali (yarış dosyasında; gizli bilgi içermez).</summary>
public sealed record RaceSent(string Server, string Hash, int Revision, DateTime SentUtc);

/// <summary>
/// Revizyon 73: yarışın merkezi sunucuya gönderilmesi ve saha görevleri. Yalnızca OKUR; yazdığı tek şey yarış meta'sıdır (<c>central_race_uid</c>,
/// <c>central_race_sent</c>). Görev kaynağı yerel kurulumdur (<see cref="GetDeviceTree"/>) — ikinci bir atama sistemi yoktur.
/// </summary>
public sealed partial class EventRuntime
{
    private const string CentralRaceSentKey = "central_race_sent";

    public RaceSent? CentralRaceSent
    {
        get
        {
            try
            {
                return Db.GetSetting(CentralRaceSentKey) is { Length: > 0 } s ? JsonSerializer.Deserialize<RaceSent>(s) : null;
            }
            catch (JsonException)
            {
                return null;   // bozuk meta: "gönderilmedi" sayılır; yeniden göndermek zararsızdır
            }
        }
    }

    public void MarkCentralSent(RaceSent sent) => Db.SetSetting(CentralRaceSentKey, JsonSerializer.Serialize(sent));

    /// <summary>Kopyalanmış yarış klasörü başka bir yarışsa yeni kalıcı kimlik verir (sunucudaki önceki yarış değişmez).</summary>
    public void ResetCentralIdentity()
    {
        EnsureWritable();
        Db.SetSetting(CentralRaceUidKey, Guid.NewGuid().ToString("D"));
        Db.SetSetting(CentralRaceSentKey, "");
    }

    /// <summary>Gönderilecek paket. <c>Problems</c> doluysa gönderilmez. <paramref name="check"/>: sunucuda hiçbir şey yazmayan ön denetim.</summary>
    public (string? Uid, CentralRacePublish? Body, IReadOnlyList<RaceSendProblem> Problems) BuildCentralPublish(bool check = false)
    {
        if (ReadOnly) return (null, null, [new("Yarış", "Yarış salt okunur açık; gönderilemez.")]);
        var problems = CentralSendProblems();
        if (problems.Count > 0) return (CentralRaceUid, null, problems);
        var (uid, upload, problem) = BuildCentralUpload();
        if (uid is null || upload is null) return (null, null, [new("Yarış", problem ?? "Yarış gönderilemiyor.")]);
        return (uid, PublishOf(uid, upload) with { CheckOnly = check }, []);
    }

    /// <summary>Yerel ön kontrol: yarış kurulumu, kontrol noktası atamaları, merkezi envanter eşleşmesi. Boş = sorun yok.</summary>
    public IReadOnlyList<RaceSendProblem> CentralSendProblems()
    {
        var list = new List<RaceSendProblem>();
        if (DataClass != DataClass.Real) return [new("Yarış", "Simülasyon yarışı merkezi sunucuya gönderilmez.")];
        if (Engine.Races.Count == 0) return [new("Yarış", "Yarışta mesafe yok; önce yarış kurulumunu tamamlayın.")];
        if (EventDate is null) list.Add(new("Yarış", "Yarış tarihi girilmemiş (aynı adlı yarışlar karışmasın diye zorunlu)."));
        foreach (var race in Engine.Races)
        {
            if (DistanceSetupProblem(race.Id) is { } p) list.Add(new(race.Name, p));
        }
        var tree = GetDeviceTree();
        list.AddRange(tree.Problems.Select(p => new RaceSendProblem("Yarış", p)));
        foreach (var (where, p) in PointsOf(tree))
        {
            list.AddRange(p.Problems.Select(x => new RaceSendProblem(where, x)));
            foreach (var pc in p.Computers.Where(c => c.Computer.Role != ComputerRole.Main))
            {
                if (CentralComputerKeyOf(pc.Computer.Name) is null)
                    list.Add(new(where, $"\"{pc.Computer.Name}\" bilgisayarı merkezi envanterde değil; Web Admin'de tanımlayıp kurulumda merkezi kaydı seçin."));
                list.AddRange(pc.Readers.Where(r => CentralReaderUidOf(r.Config) is null)
                    .Select(r => new RaceSendProblem(where, $"\"{r.Config.Name}\" reader'ı merkezi envanterde değil; Web Admin'de tanımlayıp kurulumda merkezi kaydı seçin.")));
            }
        }
        return list;
    }

    /// <summary>Gönderilecek yapılandırmanın özeti (resmi start hariç); son gönderilenle farklıysa güncelleme gerekir. Kimlik yoksa null.</summary>
    public string? CentralConfigHash() => CentralRaceUid is { } uid && DataClass == DataClass.Real ? HashOf(PublishOf(uid, CentralUploadOf(uid))) : null;

    public static string HashOf(CentralRacePublish body) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body with
    {
        OfficialStart = false, CheckOnly = false, Distances = [.. body.Distances.Select(d => d with { OfficialStart = null })],
    }))).ToLowerInvariant();

    private CentralRacePublish PublishOf(string uid, CentralRaceUpload u)
    {
        var plan = new List<CentralAssignmentUpload>();
        foreach (var (_, p) in PointsOf(GetDeviceTree()))
        {
            foreach (var pc in p.Computers)
            {
                bool main = pc.Computer.Role == ComputerRole.Main;
                string pcUid = main ? "" : CentralComputerKeyOf(pc.Computer.Name)?[DeviceInventory.CentralPrefix.Length..] ?? "";
                if (!main && pcUid.Length == 0) continue;   // ön kontrol bunu sorun olarak bildirir
                plan.Add(new($"{uid}/p{p.Point.Id}", pcUid, main ? MainMachineName : pc.Computer.Name,
                    [.. pc.Readers.Select(r => new CentralPlanReader(CentralReaderUidOf(r.Config) ?? "", r.Config.Name))]));
            }
        }
        return new(u.Name, u.Date, u.Organization, u.Distances, plan, OfficialStartRunning, false) { ChipMap = CentralChipMap(uid) };
    }

    /// <summary>
    /// Revizyon 103: saha GEÇEN SPORCU sayacı için sporcu ↔ chip listesi (TagList / StartList eşleşmesinin motordaki hâli; yalnızca okur).
    /// Mesafesi atanmamış ya da chip'i olmayan sporcu yazılmaz. Kişisel veri YOK: anahtar iç sporcu kimliği, grup yalnızca resmi startı ayrı
    /// verilebilen yarış grubunun adı. Sıra kimliğe göre (aynı içerik = aynı özet).
    /// </summary>
    public IReadOnlyList<CentralChipAthlete> CentralChipMap(string uid)
    {
        uid = uid.Trim().ToLowerInvariant();
        var races = Engine.Races.Select(r => r.Id).ToHashSet();
        var groups = Groups.ToDictionary(g => g.Id, g => g.Name);
        // Reader chip kimliği biçimi dışındaki (eski dosyadan gelmiş) değer sunucuya gönderilmez; sunucu bütün listeyi reddederdi.
        static bool Sendable(string chip) => chip.Trim() is { Length: > 0 and <= 32 } c && c.All(char.IsAsciiLetterOrDigit);
        return [.. Engine.Athletes.Where(a => races.Contains(a.RaceId) && Sendable(a.ChipId)).OrderBy(a => a.Id)
            .Select(a => new CentralChipAthlete(a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{uid}/d{a.RaceId}",
                a.GroupId != RaceGroup.None && groups.TryGetValue(a.GroupId, out var g) ? g : null, [a.ChipId.Trim().ToUpperInvariant()]))];
    }

    /// <summary>Fiziksel noktalar bir kez; "Mesafe1, Mesafe2 / Nokta" metniyle.</summary>
    internal static IEnumerable<(string Where, PointDevices Point)> PointsOf(DeviceTree tree) =>
        tree.Races.SelectMany(r => r.Points.Select(p => (r.Race.Name, Point: p))).GroupBy(x => x.Point.Point.Id)
            .Select(g => (string.Join(", ", g.Select(x => x.Name).Distinct()) + " / " + g.First().Point.Point.Name, g.First().Point));

    /// <summary>Reader merkezi envanterden atandıysa kimliği (GUID); değilse null.</summary>
    public static string? CentralReaderUidOf(ReaderConfig c) =>
        InventoryKeyOf(c) is { } k && DeviceInventory.IsCentralKey(k) ? k[DeviceInventory.CentralPrefix.Length..] : null;

    /// <summary>Yarıştaki bilgisayarın merkezi kimliği (GUID); merkezi değilse null.</summary>
    public string? CentralComputerUidOf(string computerName) => CentralComputerKeyOf(computerName)?[DeviceInventory.CentralPrefix.Length..];
}
