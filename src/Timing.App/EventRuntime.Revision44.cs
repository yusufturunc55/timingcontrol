using System.Net;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 44: bir kontrol noktasındaki bilgisayar ve ona bağlı (bu noktadaki) reader'lar.</summary>
/// <param name="Linked">Bilgisayar bu noktaya açıkça atanmış (reader'ı olmasa da görünür; reader'ı yoksa noktadan kaldırılabilir).</param>
public sealed record PointComputer(ComputerInfo Computer, IReadOnlyList<ReaderRuntime> Readers, bool Linked);

/// <summary>Revizyon 44: mesafenin parkurundaki bir nokta ve cihazları (yalnızca görünüm; veri reader / bilgisayar kayıtlarındadır).</summary>
/// <param name="Metres">Noktanın BU mesafedeki metresi (mesafe başına bağımsız).</param>
/// <param name="OtherRaces">Aynı fiziksel noktayı (aynı cihazları) kullanan diğer mesafeler.</param>
/// <param name="NoComputer">Bilgisayarı belirtilmemiş reader'lar (ana Finish dışında).</param>
/// <param name="FileSources">ReaderData / eski program dosya kaynakları (bağlantı kurulmaz; noktayı "reader'lı" sayar).</param>
/// <param name="Problems">Kurulumu engelleyen kısa açıklamalar (boşsa nokta tamam).</param>
/// <param name="MainDirect">Revizyon 54: ortak Start / Finish'in ana makinedeki noktası — reader ana ekrandan IP ile bağlanır; reader'sız olması kurulumu engellemez.</param>
public sealed record PointDevices(TimingPoint Point, double Metres, IReadOnlyList<string> OtherRaces, IReadOnlyList<PointComputer> Computers,
    IReadOnlyList<ReaderRuntime> NoComputer, int FileSources, IReadOnlyList<string> Problems, bool MainDirect = false);

public sealed record RaceDevices(Race Race, IReadOnlyList<PointDevices> Points)
{
    public int ProblemCount => Points.Sum(p => p.Problems.Count);
}

/// <param name="Outside">Hiçbir mesafenin parkurunda olmayan noktalardaki reader'lar (uyarı; silinmez).</param>
/// <param name="Problems">Yarış geneli sorunlar (ör. birden çok ana makine).</param>
public sealed record DeviceTree(IReadOnlyList<RaceDevices> Races, IReadOnlyList<ReaderRuntime> Outside, IReadOnlyList<string> Problems)
{
    /// <summary>Kurulumu engelleyen bütün sorunlar ("Mesafe / Nokta: sorun"; aynı fiziksel nokta bir kez).</summary>
    public IReadOnlyList<string> AllProblems() =>
    [
        .. Problems,
        .. Races.SelectMany(r => r.Points).GroupBy(p => p.Point.Id).Select(g => g.First())
            .SelectMany(p => p.Problems.Select(x => $"{p.Point.Name}: {x}")),
    ];
}

/// <summary>Revizyon 44: başka mesafede kurulmuş, bu noktada da kullanılabilecek cihaz grubu (aynı fiziksel nokta olur).</summary>
public sealed record SharedDeviceCandidate(int SourcePointId, string Text);

public sealed partial class EventRuntime
{
    /// <summary>Bilgisayarın açıkça atandığı noktalar (YBT.db meta, JSON [[bilgisayarId, noktaId], …]). Bilgisayar kaydının kendi PointId'si de atamadır.</summary>
    public const string ComputerPointsKey = "computer_points";

    // ===================================================================== ağaç (yalnızca okur)

    /// <summary>
    /// Revizyon 44: kurulumun "Bilgisayarlar ve Reader'lar" adımı — Mesafe → Nokta → Bilgisayar → Reader. Mesafeler ve noktalar YALNIZCA açık
    /// yarışın parkurlarından gelir (burada nokta oluşturulmaz). Aynı fiziksel nokta birden çok mesafede ise cihazları ortaktır (aynı kayıtlar).
    /// </summary>
    public DeviceTree GetDeviceTree()
    {
        var computers = GetComputers();
        var links = ComputerPointLinks();
        int mainFinish = MainFinish?.Id ?? -1;
        var main = computers.FirstOrDefault(c => c.Role == ComputerRole.Main);
        var all = Readers.ToList();
        var removed = RemovedReaderIds();   // Revizyon 54: yarıştan kaldırılmış (geçmişi korunan) reader'lar atama sayılmaz
        var live = all.Where(r => !IsFileReader(r.Config) && !removed.Contains(r.Config.Id)).ToList();
        var courses = Engine.Races.ToDictionary(r => r.Id, r => GetCourse(r.Id).Points);
        var usedPoints = courses.Values.SelectMany(c => c.Select(e => e.Point.Id)).ToHashSet();
        var duplicates = DuplicateReaderAddresses(live);

        PointDevices Build(Race race, CourseEntry e)
        {
            var p = e.Point;
            var here = live.Where(r => r.Config.PointId == p.Id).ToList();
            var list = new List<PointComputer>();
            foreach (var c in computers)
            {
                var readers = c.Readers.Where(r => r.Config.PointId == p.Id).ToList();
                // Revizyon 46: ana makine ana Finish'e kendiliğinden bağlanmaz (uzak Finish başka bilgisayarda olabilir).
                bool linked = c.Stored && (c.PointId == p.Id || links.Contains((c.Id, p.Id)));
                if (readers.Count > 0 || linked) list.Add(new PointComputer(c, readers, linked));
            }
            var noComputer = here.Where(r => list.All(pc => !pc.Readers.Contains(r))).ToList();
            int files = all.Count(r => r.Config.PointId == p.Id && IsFileReader(r.Config));
            var problems = new List<string>();
            bool mainDirect = IsMainDirectPoint(p.Id);
            if (here.Count == 0 && files == 0 && !mainDirect)
            {
                problems.Add(list.Count == 0 ? "bilgisayar ve reader seçilmedi" : "reader seçilmedi");
            }
            foreach (var pc in list.Where(pc => pc.Readers.Count == 0 && (here.Count > 0 || files > 0)))
            {
                problems.Add($"\"{pc.Computer.Name}\" bilgisayarında reader yok (reader ekleyin ya da bilgisayarı noktadan kaldırın)");
            }
            if (noComputer.Count > 0) problems.Add("bilgisayarı belirtilmemiş reader: " + string.Join(", ", noComputer.Select(r => r.Config.Name)));
            var dup = here.Where(r => duplicates.Contains(r.Config.Id)).Select(r => $"{r.Config.Name} ({r.Config.Host}:{r.Config.Port})").ToList();
            if (dup.Count > 0) problems.Add("aynı bilgisayarda aynı IP:port ile birden çok reader: " + string.Join(", ", dup));
            // Revizyon 46: reader envanterde başka bilgisayara bağlıysa (envanter sonradan değiştiyse) seçim hatalıdır.
            if (Inventory is { } inv)
            {
                foreach (var pc in list)
                {
                    string owner = pc.Computer.Role == ComputerRole.Main ? DeviceInventory.MainOwnerKey
                        : inv.Computers.FirstOrDefault(x => SameName(x.Name, pc.Computer.Name))?.Key ?? "";
                    foreach (var r in pc.Readers)
                    {
                        if (InventoryKeyOf(r.Config) is { } key && inv.Reader(key) is { } ir && owner.Length > 0 && DeviceInventory.BelongsElsewhere(ir, owner))
                        {
                            problems.Add($"{r.Config.Name} envanterde \"{inv.ComputerDisplay(ir.Computer)}\" bilgisayarına bağlı, \"{pc.Computer.Name}\" seçili");
                        }
                    }
                }
            }
            var others = Engine.Races.Where(r => r.Id != race.Id && courses[r.Id].Any(x => x.Point.Id == p.Id)).Select(r => r.Name).ToList();
            return new PointDevices(p, e.DistanceM, others, list, noComputer, files, problems, mainDirect);
        }

        var races = Engine.Races.Select(r => new RaceDevices(r, [.. courses[r.Id].Select(e => Build(r, e))])).ToList();
        var outside = live.Where(r => !usedPoints.Contains(r.Config.PointId)).ToList();
        var general = new List<string>();
        if (computers.Count(c => c.Role == ComputerRole.Main) > 1) general.Add("birden fazla ana makine tanımlı");
        _ = main;
        return new DeviceTree(races, outside, general);
    }

    /// <summary>
    /// Aynı bilgisayardaki aynı IP:port reader'ları (mükerrer cihaz). Farklı saha bilgisayarlarında aynı yerel IP olabilir — o durum sorun DEĞİLDİR.
    /// Ana Finish'in bilgisayar adı boş reader'ları ana makinenin reader'ıdır.
    /// </summary>
    private HashSet<int> DuplicateReaderAddresses(IReadOnlyList<ReaderRuntime> live)
    {
        if (DataClass == DataClass.Sim) return [];
        return [.. live.Where(r => !HasNoAddress(r.Config)).GroupBy(r => (ComputerKey(r.Config), r.Config.Host.Trim().ToLowerInvariant(), r.Config.Port))
            .Where(g => g.Count() > 1).SelectMany(g => g.Select(r => r.Config.Id))];
    }

    /// <summary>Reader'ın bilgisayar anahtarı: boş ad ya da ana makinenin adı = "" (ana makine); diğerleri küçük harf ad.</summary>
    private string ComputerKey(ReaderConfig c)
    {
        string name = c.ComputerName.Trim();
        if (name.Length == 0) return "";
        var main = Db.GetComputers().FirstOrDefault(x => x.Role == 0);
        return main is not null && SameName(main.Name, name) ? "" : name.ToLowerInvariant();
    }

    // ===================================================================== bilgisayar ↔ nokta ataması

    private HashSet<(int ComputerId, int PointId)> ComputerPointLinks()
    {
        var set = new HashSet<(int, int)>();
        if (Db.GetSetting(ComputerPointsKey) is not { Length: > 0 } json) return set;
        try
        {
            foreach (var pair in JsonSerializer.Deserialize<int[][]>(json) ?? [])
            {
                if (pair.Length == 2) set.Add((pair[0], pair[1]));
            }
        }
        catch (JsonException ex)
        {
            _log.Error("Bilgisayar–nokta atamaları okunamadı (computer_points); reader kayıtları değişmedi.", ex);
        }
        return set;
    }

    private void SaveComputerPointLinks(HashSet<(int ComputerId, int PointId)> links)
    {
        var stored = Db.GetComputers().Select(c => c.Id).ToHashSet();
        var points = Engine.Points.Select(p => p.Id).ToHashSet();
        Db.SetSetting(ComputerPointsKey, JsonSerializer.Serialize(links.Where(l => stored.Contains(l.ComputerId) && points.Contains(l.PointId))
            .OrderBy(l => l.ComputerId).ThenBy(l => l.PointId).Select(l => new[] { l.ComputerId, l.PointId }).ToArray()));
    }

    /// <summary>Kayıtlı bilgisayarı bir noktaya atar (aynı bilgisayar birden çok noktada, bir noktada birden çok bilgisayar olabilir). Yeni kayıt açılmaz.</summary>
    public void AssignComputerToPoint(int computerId, int pointId)
    {
        EnsureWritable();
        var c = Db.GetComputers().FirstOrDefault(x => x.Id == computerId) ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        var p = Engine.Points.FirstOrDefault(x => x.Id == pointId) ?? throw new ArgumentException("Nokta bulunamadı.");
        if (c.PointId == 0)
        {
            Db.SaveComputer(c with { PointId = pointId });   // ilk nokta bilgisayarın kendi kaydına yazılır
        }
        else if (c.PointId != pointId)
        {
            var links = ComputerPointLinks();
            if (links.Add((computerId, pointId))) SaveComputerPointLinks(links);
        }
        _log.Info($"Bilgisayar \"{c.Name}\" \"{p.Name}\" noktasına atandı (yeni bilgisayar kaydı açılmadı).");
        StructureChanged?.Invoke();
    }

    /// <summary>
    /// Bilgisayarı noktadan kaldırır. Bu noktada bilgisayara bağlı reader varsa kaldırılmaz (önce reader'lar silinmeli). Bilgisayar kaydı silinmez.
    /// </summary>
    public void RemoveComputerFromPoint(int computerId, int pointId)
    {
        EnsureWritable();
        var c = Db.GetComputers().FirstOrDefault(x => x.Id == computerId) ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        var info = GetComputers().First(x => x.Stored && x.Id == computerId);
        int here = info.Readers.Count(r => r.Config.PointId == pointId);
        if (here > 0) throw new InvalidOperationException($"\"{c.Name}\" bu noktada {here} reader'a sahip; önce reader'ları silin.");
        var links = ComputerPointLinks();
        bool changed = links.Remove((computerId, pointId));
        if (c.PointId == pointId)
        {
            // Kaydın kendi noktası başka atamaya taşınır (yoksa boşalır).
            var next = links.FirstOrDefault(l => l.ComputerId == computerId);
            Db.SaveComputer(c with { PointId = next.PointId });
            if (next.PointId != 0) links.Remove(next);
            changed = true;
        }
        if (changed) SaveComputerPointLinks(links);
        _log.Info($"Bilgisayar \"{c.Name}\" \"{Engine.Points.FirstOrDefault(p => p.Id == pointId)?.Name}\" noktasından kaldırıldı (bilgisayar kaydı korunur).");
        StructureChanged?.Invoke();
    }

    /// <summary>
    /// Revizyon 44: noktaya yeni bilgisayar ekler ve atar. <paramref name="address"/>: IP adresi ya da bağlantı kimliği (IP değilse kimlik olarak saklanır).
    /// Benzersizlik program tarafından sağlanır (kayıt numarası; ad yarış içinde benzersiz) — kullanıcıdan teknik kimlik istenmez.
    /// </summary>
    public ComputerInfo AddComputerAtPoint(string name, string address, ComputerRole role, int pointId)
    {
        EnsureWritable();
        if (Engine.Points.All(p => p.Id != pointId)) throw new ArgumentException("Nokta bulunamadı.");
        if (role == ComputerRole.Main && Db.GetComputers().Any(c => c.Role == 0)) throw new ArgumentException("Ana makine zaten tanımlı; listeden seçin.");
        var (ip, connectionId) = SplitComputerAddress(address);
        var saved = SaveComputer(new ComputerRecord(0, name, connectionId, ip, (int)role, pointId));
        return saved;
    }

    /// <summary>"IP adresi veya bağlantı kimliği" alanı: geçerli IP → IP; rakam ve noktadan oluşan ama geçersiz IP → hata; diğer metin → bağlantı kimliği.</summary>
    public static (string Ip, string ConnectionId) SplitComputerAddress(string? address)
    {
        string v = (address ?? "").Trim();
        if (v.Length == 0) return ("", "");
        if (v.All(ch => char.IsAsciiDigit(ch) || ch == '.'))
        {
            if (v.Count(ch => ch == '.') != 3 || !IPAddress.TryParse(v, out _)) throw new ArgumentException($"\"{v}\" geçerli bir IP adresi değil (ör. 192.168.1.20).");
            return (v, "");
        }
        if (IPAddress.TryParse(v, out var any) && any.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return (v, "");
        if (v.Length > 60) throw new ArgumentException("Bağlantı kimliği en fazla 60 karakter olabilir.");
        return ("", v);
    }

    /// <summary>Bilgisayarın adresi (IP ya da bağlantı kimliği) tek metin olarak.</summary>
    public static string ComputerAddress(ComputerInfo c) => c.Ip.Length > 0 ? c.Ip : c.DeviceId;

    /// <summary>Kayıtlı bilgisayarın adını / adresini değiştirir (nokta atamaları ve reader'ları korunur).</summary>
    public ComputerInfo UpdateComputer(int computerId, string name, string address)
    {
        var c = Db.GetComputers().FirstOrDefault(x => x.Id == computerId) ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        var (ip, connectionId) = SplitComputerAddress(address);
        return SaveComputer(c with { Name = name, Ip = ip, DeviceId = connectionId });
    }

    // ===================================================================== reader

    /// <summary>
    /// Revizyon 44: bilgisayarın altına, bulunduğu noktaya reader ekler — nokta ve bilgisayar kutucuktan gelir. Ana makinenin ana Finish reader'ı
    /// önceki kurala göre bilgisayar adı boş kaydedilir. Aynı bilgisayarda aynı IP:port reddedilir; farklı bilgisayarlarda aynı yerel IP kabul edilir.
    /// </summary>
    public ReaderRuntime AddReaderAt(int computerId, int pointId, string name, string host, int port)
    {
        EnsureWritable();
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId) ?? throw new ArgumentException("Nokta bulunamadı.");
        var computer = GetComputers().FirstOrDefault(c => c.Id == computerId && (c.Stored || computerId == 0))
                       ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        bool mainFinishReader = computer.Role == ComputerRole.Main && pointId == MainFinish?.Id;
        if (!computer.Stored && !mainFinishReader) throw new ArgumentException("Önce bilgisayarı kaydedin.");
        string pcName = mainFinishReader ? "" : computer.Name;
        string pcIp = mainFinishReader ? "" : computer.Ip;
        var config = new ReaderConfig(0, name, host, port, pointId, true, ComputerName: pcName, ComputerIp: pcIp);
        var saved = SaveReader(config);
        if (computer.Stored && computer.PointId != pointId && !ComputerPointLinks().Contains((computer.Id, pointId)) && computer.PointId != 0)
        {
            var links = ComputerPointLinks();
            links.Add((computer.Id, pointId));
            SaveComputerPointLinks(links);
        }
        _log.Info($"Kurulum: \"{point.Name}\" noktasında \"{(mainFinishReader ? "Ana Makine" : computer.Name)}\" bilgisayarına reader eklendi: {saved.Config.Name} ({saved.Config.Host}:{saved.Config.Port}).");
        return saved;
    }

    /// <summary>Reader'ın yalnızca adını, IP'sini ve portunu değiştirir (nokta, bilgisayar, ham okumalar değişmez).</summary>
    public ReaderRuntime UpdateReaderAddress(int readerId, string name, string host, int port)
    {
        var r = Readers.FirstOrDefault(x => x.Config.Id == readerId) ?? throw new ArgumentException("Reader bulunamadı.");
        return SaveReader(r.Config with { Name = name, Host = host, Port = port });
    }

    /// <summary>Bu nokta / bilgisayar için önerilen reader adı (sayı sabit değil: mevcut reader sayısına göre sıradaki numara).</summary>
    public string SuggestReaderName(int pointId)
    {
        var p = Engine.Points.FirstOrDefault(x => x.Id == pointId);
        string baseName = p?.Name ?? "Reader";
        int n = Readers.Count(r => r.Config.PointId == pointId) + 1;
        string candidate;
        do candidate = $"{baseName} R{n++:00}"; while (Readers.Any(r => SameName(r.Config.Name, candidate)));
        return candidate;
    }

    /// <summary>Reader'ı aynı noktayı kullanan mesafeler (silme uyarısı için).</summary>
    public IReadOnlyList<string> RacesUsingPoint(int pointId) =>
        [.. Engine.Races.Where(r => GetCourse(r.Id).Points.Any(e => e.Point.Id == pointId)).Select(r => r.Name)];

    // ===================================================================== ortak cihaz

    /// <summary>
    /// Revizyon 44: <paramref name="pointId"/> (mesafe <paramref name="raceId"/>'nin parkurunda, henüz cihazı ya da verisi yok) için başka mesafede kurulmuş
    /// cihaz grupları. Start / TP: aynı türde, reader'lı nokta (<see cref="ReaderShareCandidates"/> kuralı). Finish: reader'lı başka Finish noktası.
    /// Seçilince bu mesafe o fiziksel noktayı kullanır — yeni bilgisayar / reader kaydı açılmaz; metre bu mesafede aynen kalır.
    /// </summary>
    public IReadOnlyList<SharedDeviceCandidate> SharedDeviceCandidates(int raceId, int pointId)
    {
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId);
        if (point is null || PointsWithData().Contains(pointId)) return [];
        var course = GetCourse(raceId).Points;
        if (course.All(e => e.Point.Id != pointId)) return [];
        var readerPoints = Readers.Where(r => !IsFileReader(r.Config)).GroupBy(r => r.Config.PointId).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<SharedDeviceCandidate>();
        foreach (var (sourceId, readers) in readerPoints)
        {
            if (sourceId == pointId || course.Any(e => e.Point.Id == sourceId)) continue;
            var source = Engine.Points.FirstOrDefault(p => p.Id == sourceId);
            if (source is null || source.Kind != point.Kind) continue;
            bool ok = point.Kind == PointKind.Finish
                ? FinishOf(raceId)?.Id == pointId
                : ReaderShareCandidates(sourceId).Any(c => c.RaceId == raceId && c.PointId == pointId);
            if (!ok) continue;
            var pcs = readers.Select(r => ComputerKey(r.Config).Length == 0 ? MainComputerName() : r.Config.ComputerName).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
            string races = string.Join(", ", RacesUsingPoint(sourceId));
            result.Add(new SharedDeviceCandidate(sourceId, $"{source.Name} ({races}) — {string.Join(", ", pcs)} · {readers.Count} reader"));
        }
        return result;
    }

    /// <summary>Seçilen ortak cihaz grubunu bu mesafenin noktasında kullanır (aynı fiziksel nokta; yeni kayıt yok).</summary>
    public void UseSharedDevices(int raceId, int pointId, int sourcePointId)
    {
        EnsureWritable();
        if (SharedDeviceCandidates(raceId, pointId).All(c => c.SourcePointId != sourcePointId))
        {
            throw new ArgumentException("Bu cihazlar bu noktada kullanılamaz (nokta türü farklı ya da noktanın kendi verisi var).");
        }
        var point = Engine.Points.First(p => p.Id == pointId);
        if (point.Kind == PointKind.Finish) SetRaceFinish(raceId, sourcePointId);
        else ShareReaderPoint(sourcePointId, raceId, pointId);
        _log.Info($"Revizyon 44: \"{Engine.Races.First(r => r.Id == raceId).Name}\" mesafesinde \"{point.Name}\" yerine ortak \"{Engine.Points.First(p => p.Id == sourcePointId).Name}\" " +
                  "cihazları kullanılıyor. Yeni bilgisayar / reader kaydı açılmadı; diğer mesafelerin parkuru değişmedi.");
    }

    // ===================================================================== mükerrer bağlantı koruması

    /// <summary>
    /// Bu bilgisayardan aynı IP:port'a ikinci bağlantı açılmaz (farklı saha bilgisayarlarında aynı yerel IP olabilir; ana makineden ikisi aynı cihaza gider).
    /// Gerçek yarışta ve dosya kaynağı olmayan reader'larda denetlenir. Bağlantı açılmazsa reader olayına ve günlüğe yazılır.
    /// </summary>
    private ReaderRuntime? SameAddressSession(ReaderRuntime runtime)
    {
        if (DataClass != DataClass.Real) return null;
        var c = runtime.Config;
        lock (_readers)
        {
            return _readers.FirstOrDefault(r => !ReferenceEquals(r, runtime) && r.Session is not null && !IsFileReader(r.Config)
                && string.Equals(r.Config.Host.Trim(), c.Host.Trim(), StringComparison.OrdinalIgnoreCase) && r.Config.Port == c.Port);
        }
    }

    /// <summary>
    /// Revizyon 49: "Tümünü Bağla" planı (yalnızca okur). Adresi tek bilgisayarda tanımlı reader'lar eskisi gibi bağlanır. Aynı IP:port birden çok
    /// bilgisayarın kaydındaysa yalnızca BU bilgisayarın kaydı (ana makine ya da adı / IP'si bu bilgisayar olan saha bilgisayarı) bağlanır; bu
    /// bilgisayarın kaydı yoksa ya da birden fazlaysa hiçbiri bağlanmaz (hangi cihaz olduğu belirsiz) ve nedeni bildirilir.
    /// </summary>
    public (IReadOnlyList<ReaderRuntime> Connect, IReadOnlyList<(ReaderRuntime Reader, string Why)> Skipped) PlanConnectAll()
    {
        var enabled = Readers.Where(r => r.Config.Enabled).ToList();
        // Simülasyon reader'ları aynı sanal adresi paylaşır ve fiziksel cihaza bağlanmaz: kural yalnızca gerçek yarışta (SameAddressSession ile aynı).
        if (DataClass != DataClass.Real) return (enabled, []);
        var connect = new List<ReaderRuntime>();
        var skipped = new List<(ReaderRuntime, string)>();
        var computers = Db.GetComputers();
        bool Local(ReaderRuntime r)
        {
            string key = ComputerKey(r.Config);
            if (key.Length == 0) return true; // ana makine
            var pc = computers.FirstOrDefault(c => SameName(c.Name, r.Config.ComputerName));
            return IsThisComputer(r.Config.ComputerName.Trim(), pc?.Ip ?? "");
        }
        bool central = CentralRaceUid is not null;
        bool AgentOwned(ReaderRuntime r) =>
            central && ComputerKey(r.Config).Length > 0 && !Local(r) &&
            r.Config.DeviceId.StartsWith(Timing.Storage.DeviceInventory.CentralPrefix, StringComparison.OrdinalIgnoreCase);
        foreach (var group in enabled.GroupBy(r => IsFileReader(r.Config) || HasNoAddress(r.Config)
                     ? "#" + r.Config.Id // dosya / adressiz kayıt: kendi başına (Connect kendi kuralını uygular)
                     : r.Config.Host.Trim().ToLowerInvariant() + ":" + r.Config.Port))
        {
            var list = group.ToList();
            if (list.Count == 1 || list.Select(r => ComputerKey(r.Config)).Distinct().Count() == 1)
            {
                // Revizyon 102: yarış merkeze bağlıyken başka bir saha bilgisayarına atanmış MERKEZİ envanter reader'ının veri bağlantısının sahibi
                // o bilgisayardaki YBT Agent'tır (okumalar merkez üzerinden gelir). Toplu bağlantıda bu bilgisayardan ikinci bir TCP bağlantısı
                // AÇILMAZ; reader satırından tek tek bilinçli bağlanma (Connect) ve merkezsiz kurulumdaki eski davranış korunur.
                foreach (var r in list)
                {
                    if (!AgentOwned(r)) connect.Add(r);
                    else skipped.Add((r, $"Bu reader \"{r.Config.ComputerName.Trim()}\" saha bilgisayarına atanmış; veri bağlantısının sahibi o bilgisayardaki " +
                                         "YBT Agent (okumalar merkezi sunucu üzerinden gelir). Toplu bağlantıda bu bilgisayardan ikinci bağlantı açılmadı."));
                }
                continue;
            }
            var local = list.Where(Local).ToList();
            string where = string.Join(", ", list.Select(r => $"\"{r.Config.Name}\" ({(ComputerKey(r.Config).Length == 0 ? MainComputerName() : r.Config.ComputerName)})"));
            if (local.Count == 1)
            {
                connect.Add(local[0]);
                foreach (var r in list.Where(r => !ReferenceEquals(r, local[0])))
                    skipped.Add((r, $"{group.Key} adresi birden çok bilgisayarda tanımlı ({where}); bu bilgisayardan yalnızca \"{local[0].Config.Name}\" kaydıyla bağlanıldı. Bu kayıt kendi saha bilgisayarında bağlanmalı."));
            }
            else
            {
                foreach (var r in list)
                    skipped.Add((r, $"{group.Key} adresi birden çok bilgisayarda tanımlı ({where}) ve bu bilgisayara ait {(local.Count == 0 ? "kayıt yok" : "birden fazla kayıt var")}; hangi cihaz olduğu belirsiz olduğundan bağlanılmadı."));
            }
        }
        return (connect, skipped);
    }
}
