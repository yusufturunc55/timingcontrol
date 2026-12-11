using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 41: kurulum sihirbazının adımları (sıra = ekrandaki sıra).</summary>
public enum SetupStep
{
    RaceInfo = 0,
    TagList = 1,
    StartList = 2,
    Distances = 3,
    Readers = 4,
    Timing = 5,
    Awards = 6,
    Summary = 7,
}

/// <summary>Kurulum özetindeki durum: Tamamlandı / Eksik / Uyarı / Henüz yapılandırılmadı.</summary>
public enum SetupStatus
{
    Done,
    Missing,
    Warning,
    NotConfigured,
}

/// <summary>Bilgisayarın kurulumdaki rolü.</summary>
public enum ComputerRole
{
    /// <summary>Ana makine (ana Finish; sonuçların hesaplandığı bilgisayar).</summary>
    Main = 0,
    /// <summary>Saha bilgisayarı (Start / TP / ek Finish noktasında reader'ları dinleyen bilgisayar).</summary>
    Field = 1,
}

/// <summary>
/// Revizyon 41: yarışın kurulum durumu (YBT.db meta <c>setup_state</c>, JSON). Yarışa özeldir; programın ayar dosyasında tutulmaz.
/// Meta kaydı OLMAYAN yarış (sihirbazdan önce oluşturulmuş ya da eski program yarışı) "kurulumu tamamlanmış" sayılır; sihirbaz kendiliğinden açılmaz.
/// </summary>
public sealed record SetupState(int CurrentStep, bool Finished, IReadOnlyList<int> Skipped, DateTime UpdatedUtc, DateTime? FinishedUtc = null);

/// <summary>Kurulum özetinin bir satırı. <paramref name="Critical"/>: eksikse kurulum tamamlanamaz.</summary>
public sealed record SetupItem(SetupStep Step, string Title, SetupStatus Status, bool Critical, string Detail);

/// <summary>Kurulum özeti: adım satırları ve sayaçlar. Değerler her seferinde yarışın GERÇEK verisinden hesaplanır (tek doğru kaynak).</summary>
public sealed record SetupSummary(IReadOnlyList<SetupItem> Items, int Athletes, int Races, int Checkpoints, int Computers, int Readers, int ConnectedReaders,
    string StartWindow, bool Offline)
{
    /// <summary>Kurulumu engelleyen (kritik ve eksik) satırlar.</summary>
    public IReadOnlyList<SetupItem> Blocking => [.. Items.Where(i => i.Critical && i.Status is SetupStatus.Missing or SetupStatus.NotConfigured)];

    public bool CanComplete => Blocking.Count == 0;

    public SetupItem Of(SetupStep step) => Items.First(i => i.Step == step);
}

/// <summary>Kurulumdaki bilgisayar: kayıtlı bilgisayar ya da yalnızca reader kayıtlarında adı geçen bilgisayar (<paramref name="Stored"/> = false).</summary>
public sealed record ComputerInfo(int Id, string Name, string DeviceId, string Ip, ComputerRole Role, int PointId, bool Stored, IReadOnlyList<ReaderRuntime> Readers);

/// <summary>Bağlantı testi sonucu. <paramref name="Verified"/>: yalnızca gerçekten doğrulanan bağlantı true (ör. reader TCP portu açıldı).</summary>
/// <param name="Light">Revizyon 54: ortak reader durum ışığı (reader satırlarında; yoksa eski Verified rengi).</param>
public sealed record SetupCheck(string Kind, string Name, string Target, bool Verified, string Message, ReaderLightColor? Light = null);

public sealed partial class EventRuntime
{
    public const string SetupStateKey = "setup_state";
    public const string EventDateKey = "event_date";
    public const string OrganizationKey = "organization";

    public static IReadOnlyList<string> SetupStepTitles { get; } =
        ["1. Yarış Bilgileri", "2. Tag List", "3. StartList", "4. Mesafeler ve Parkurlar", "5. Bilgisayarlar ve Reader'lar", "6. Zamanlama Ayarları", "7. Ödül Kuralları", "8. Kurulum Özeti"];

    public static string StatusText(SetupStatus s) => s switch
    {
        SetupStatus.Done => "Tamamlandı",
        SetupStatus.Missing => "Eksik",
        SetupStatus.Warning => "Uyarı",
        _ => "Henüz yapılandırılmadı",
    };

    // ===================================================================== kurulum durumu

    /// <summary>Kayıtlı kurulum durumu; yoksa (eski / sihirbaz öncesi yarış) null.</summary>
    public SetupState? GetSetupState()
    {
        if (Db.GetSetting(SetupStateKey) is not { Length: > 0 } json) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int step = root.TryGetProperty("step", out var s) && s.TryGetInt32(out int v) ? Math.Clamp(v, 0, (int)SetupStep.Summary) : 0;
            bool finished = root.TryGetProperty("finished", out var f) && f.ValueKind == JsonValueKind.True;
            var skipped = root.TryGetProperty("skipped", out var k) && k.ValueKind == JsonValueKind.Array
                ? k.EnumerateArray().Where(e => e.TryGetInt32(out _)).Select(e => e.GetInt32()).Distinct().Order().ToList()
                : [];
            DateTime updated = root.TryGetProperty("updated", out var u) && DateTime.TryParse(u.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ut) ? ut : default;
            DateTime? done = root.TryGetProperty("finishedUtc", out var d) && d.ValueKind == JsonValueKind.String
                && DateTime.TryParse(d.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
            return new SetupState(step, finished, skipped, updated, done);
        }
        catch (JsonException ex)
        {
            // Bozuk kayıt sihirbazı engellemez; kullanıcı kaldığı yeri kaybeder, veri kaybolmaz.
            _log.Error("Kurulum durumu okunamadı (setup_state); kurulum ilk adımdan gösterilecek. Yarış verileri değişmedi.", ex);
            return new SetupState(0, false, [], DateTime.UtcNow);
        }
    }

    private void WriteSetupState(SetupState state)
    {
        EnsureWritable();
        var json = JsonSerializer.Serialize(new
        {
            step = state.CurrentStep,
            finished = state.Finished,
            skipped = state.Skipped,
            updated = state.UpdatedUtc.ToString("o", CultureInfo.InvariantCulture),
            finishedUtc = state.FinishedUtc?.ToString("o", CultureInfo.InvariantCulture),
        });
        Db.SetSetting(SetupStateKey, json);
    }

    /// <summary>Kurulum sihirbazı bu yarışta yarım kalmış mı? (Açılışta sihirbazın kendiliğinden açılması için.) Eski yarışlarda false.</summary>
    public bool SetupPending => GetSetupState() is { Finished: false };

    /// <summary>Yarış için kurulumu başlatır (kayıt yoksa ilk adımla yazar). Kayıt varsa değiştirmez.</summary>
    public SetupState BeginSetup()
    {
        if (GetSetupState() is { } existing) return existing;
        var state = new SetupState((int)SetupStep.RaceInfo, false, [], DateTime.UtcNow);
        WriteSetupState(state);
        _log.Info($"Yarış kurulumu başlatıldı: \"{Name}\".");
        return state;
    }

    /// <summary>
    /// Kullanıcının bulunduğu adımı yazar (Kaydet ve Daha Sonra Devam Et / adım değişimi). <paramref name="skip"/>: adım "daha sonra" olarak
    /// geçildi (yalnızca isteğe bağlı adımlar için anlamlı; adımın verisi gelince durum yine veriden hesaplanır).
    /// </summary>
    public SetupState SaveSetupProgress(SetupStep current, SetupStep? skip = null)
    {
        // Kurulum kaydı olmayan yarış (sihirbaz öncesi / eski program) kurulumu tamamlanmış sayılır: özeti menüden açıp gezinmek
        // sihirbazın sonraki açılışlarda kendiliğinden açılmasına yol açmaz.
        var state = GetSetupState() ?? new SetupState(0, true, [], DateTime.UtcNow, DateTime.UtcNow);
        var skipped = state.Skipped.ToList();
        if (skip is { } s && !skipped.Contains((int)s)) skipped.Add((int)s);
        state = state with { CurrentStep = (int)current, Skipped = [.. skipped.Order()], UpdatedUtc = DateTime.UtcNow };
        WriteSetupState(state);
        return state;
    }

    /// <summary>
    /// "Kurulumu Tamamla ve Yarışı Aç": kritik eksik yoksa kurulumu tamamlanmış olarak işaretler. Resmi start VERİLMEZ, saat başlatılmaz,
    /// reader'lara bağlanılmaz; yalnızca kurulum durumu yazılır. Kritik eksik varsa açıklamalı hata.
    /// </summary>
    public SetupSummary CompleteSetup()
    {
        var summary = GetSetupSummary();
        if (!summary.CanComplete)
        {
            throw new InvalidOperationException("Kurulum tamamlanamaz; zorunlu eksikler: " + string.Join("; ", summary.Blocking.Select(b => $"{b.Title} — {b.Detail}")));
        }
        var state = GetSetupState() ?? new SetupState(0, false, [], DateTime.UtcNow);
        WriteSetupState(state with { CurrentStep = (int)SetupStep.Summary, Finished = true, UpdatedUtc = DateTime.UtcNow, FinishedUtc = DateTime.UtcNow });
        _log.Info($"Yarış kurulumu tamamlandı: \"{Name}\" — {summary.Athletes} sporcu, {summary.Races} mesafe, {summary.Readers} reader, " +
                  $"{summary.Computers} bilgisayar. Resmi start verilmedi, saat başlatılmadı. Uyarılar: " +
                  (summary.Items.Count(i => i.Status != SetupStatus.Done) is int n && n > 0
                      ? string.Join("; ", summary.Items.Where(i => i.Status != SetupStatus.Done).Select(i => $"{i.Title}: {StatusText(i.Status)}"))
                      : "yok") + ".");
        return summary;
    }

    // ===================================================================== yarış bilgileri

    /// <summary>Yarış tarihi (kurulumda girilen; yoksa null).</summary>
    public DateTime? EventDate => Db.GetSetting(EventDateKey) is { Length: > 0 } s
        && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public string Organization => Db.GetSetting(OrganizationKey) ?? "";

    /// <summary>Yarış bilgilerini yazar. Ad yarışın görünen adıdır; yarış KLASÖRÜNÜN adı değişmez (klasör taşınmaz, mevcut yarışın üzerine yazılmaz).</summary>
    public void SaveRaceInfo(string name, DateTime date, string organization)
    {
        EnsureWritable();
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Yarış adı boş olamaz.");
        if (name.Length > 120) throw new ArgumentException("Yarış adı en fazla 120 karakter olabilir.");
        if (date.Year is < 2000 or > 2100) throw new ArgumentException("Geçerli bir yarış tarihi girin.");
        string before = Name;
        if (!string.Equals(before, name, StringComparison.Ordinal)) Db.SetSetting("name", name);
        Db.SetSetting(EventDateKey, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Db.SetSetting(OrganizationKey, organization.Trim());
        _log.Info($"Yarış bilgileri kaydedildi: \"{name}\"" + (before != name ? $" (önceki ad \"{before}\"; klasör adı değişmedi)" : "") +
                  $", tarih {date:yyyy-MM-dd}" + (organization.Trim().Length > 0 ? $", organizasyon \"{organization.Trim()}\"" : "") + ".");
        StructureChanged?.Invoke();
    }

    // ===================================================================== mesafe kurulum bilgisi

    /// <summary>Mesafenin planlanan start saati (yalnızca bilgi; resmi start DEĞİL — resmi start Manuel Start ile verilir).</summary>
    public DateTime? GetPlannedStart(int raceId) => Db.GetRaceSetups().FirstOrDefault(s => s.RaceId == raceId)?.PlannedStart;

    public void SetPlannedStart(int raceId, DateTime? planned)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var current = Db.GetRaceSetups().FirstOrDefault(s => s.RaceId == raceId) ?? new RaceSetupRecord(raceId, null, 0);
        if (current.PlannedStart == planned) return;
        Db.SaveRaceSetup(current with { PlannedStart = planned });
        _log.Info($"Planlanan start ({race.Name}): {(planned is { } p ? p.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "boş")}. Resmi start değişmedi.");
    }

    /// <summary>Ödül sıralamasının dayanağı (false = Gun, true = Mat). Toplu Derece koruması her iki sıralamada da yapılır (daha güvenli).</summary>
    public bool AwardOnMat(int raceId) => Db.GetRaceSetups().FirstOrDefault(s => s.RaceId == raceId)?.AwardBasis == 1;

    public void SetAwardBasis(int raceId, bool onMat)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var current = Db.GetRaceSetups().FirstOrDefault(s => s.RaceId == raceId) ?? new RaceSetupRecord(raceId, null, 0);
        if (current.AwardBasis == (onMat ? 1 : 0)) return;
        Db.SaveRaceSetup(current with { AwardBasis = onMat ? 1 : 0 });
        _log.Info($"Ödül sıralama dayanağı ({race.Name}): {(onMat ? "Mat" : "Gun")}.");
    }

    // ===================================================================== bilgisayarlar

    /// <summary>
    /// Kurulumdaki bilgisayarlar: kayıtlı bilgisayarlar + yalnızca reader kayıtlarında adı geçen bilgisayarlar (eski yarış / Reader Yönetimi'nden
    /// girilmiş). Reader'lar bilgisayara ADI ile bağlıdır (büyük / küçük harf duyarsız). Dosya kaynakları (ReaderData / eski program) sayılmaz.
    /// </summary>
    public IReadOnlyList<ComputerInfo> GetComputers()
    {
        var readers = Readers.Where(r => !IsFileReader(r.Config)).ToList();
        var list = new List<ComputerInfo>();
        int mainFinish = MainFinish?.Id ?? -1;
        // Ana Finish reader'ı her zaman ana makinededir (Revizyon 15-B / 31: reader kaydında bilgisayar adı tutulmaz).
        bool MainReader(ReaderRuntime r) => r.Config.ComputerName.Trim().Length == 0 && r.Config.PointId == mainFinish;
        bool mainTaken = false;
        foreach (var c in Db.GetComputers())
        {
            bool main = c.Role == 0;
            bool takeMain = main && !mainTaken;
            mainTaken |= main;
            list.Add(new ComputerInfo(c.Id, c.Name, c.DeviceId, c.Ip, main ? ComputerRole.Main : ComputerRole.Field, c.PointId, true,
                [.. readers.Where(r => SameName(r.Config.ComputerName, c.Name) || (takeMain && MainReader(r)))]));
        }
        if (!mainTaken && readers.Where(MainReader).ToList() is { Count: > 0 } mainReaders)
        {
            list.Insert(0, new ComputerInfo(0, "Ana Makine", "", "", ComputerRole.Main, mainFinish, false, mainReaders));
        }
        foreach (var g in readers.Where(r => r.Config.ComputerName.Trim().Length > 0 && list.All(c => !SameName(c.Name, r.Config.ComputerName)))
                     .GroupBy(r => r.Config.ComputerName.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var first = g.First().Config;
            // Revizyon 46: Finish ana makinede olmak zorunda değil — kaydı olmayan bilgisayar adı saha bilgisayarı sayılır (ana Finish'te olsa da).
            list.Add(new ComputerInfo(0, g.Key, "", first.ComputerIp, ComputerRole.Field, first.PointId, false, [.. g]));
        }
        return list;
    }

    /// <summary>Hiçbir bilgisayara bağlı olmayan (bilgisayar adı boş) canlı reader'lar.</summary>
    public IReadOnlyList<ReaderRuntime> ReadersWithoutComputer()
    {
        int mainFinish = MainFinish?.Id ?? -1;
        return [.. Readers.Where(r => !IsFileReader(r.Config) && r.Config.ComputerName.Trim().Length == 0 && r.Config.PointId != mainFinish)];
    }

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Bilgisayarı kaydeder. Ad benzersizdir; IP girildiyse geçerli olmalıdır. Ad ya da IP değişirse bu bilgisayara bağlı reader kayıtlarındaki
    /// bilgisayar adı / IP'si de güncellenir (reader'ın adresi, noktası, ham okumaları değişmez). Bağlı reader'ı olan bilgisayar bağlıyken değiştirilemez.
    /// <paramref name="previousName"/>: yalnızca reader kayıtlarından gelen (kayıtsız) bilgisayar ilk kez kaydedilirken eski adı.
    /// </summary>
    public ComputerInfo SaveComputer(ComputerRecord computer, string? previousName = null)
    {
        EnsureWritable();
        string name = computer.Name.Trim();
        if (name.Length == 0) throw new ArgumentException("Bilgisayar adı boş olamaz.");
        if (name.Length > 60) throw new ArgumentException("Bilgisayar adı en fazla 60 karakter olabilir.");
        string ip = computer.Ip.Trim();
        if (ip.Length > 0 && !IPAddress.TryParse(ip, out _)) throw new ArgumentException("Geçerli bir bilgisayar IP adresi girin (ya da boş bırakın).");
        if (computer.Role is < 0 or > 1) throw new ArgumentException("Bilgisayar rolü ana makine ya da saha bilgisayarı olmalı.");
        if (computer.PointId != 0 && Engine.Points.All(p => p.Id != computer.PointId)) throw new ArgumentException("Seçilen ölçüm noktası bulunamadı.");
        var stored = Db.GetComputers();
        var old = computer.Id > 0 ? stored.FirstOrDefault(c => c.Id == computer.Id) ?? throw new ArgumentException("Bilgisayar bulunamadı.") : null;
        if (stored.Any(c => c.Id != computer.Id && SameName(c.Name, name))) throw new ArgumentException($"\"{name}\" adlı bilgisayar zaten var.");
        string oldName = old?.Name ?? previousName ?? name;
        var linked = Readers.Where(r => !IsFileReader(r.Config) && SameName(r.Config.ComputerName, oldName)).ToList();
        bool renamed = !SameName(oldName, name) || (old is not null && !string.Equals(old.Name, name, StringComparison.Ordinal));
        bool ipChanged = linked.Any(r => !string.Equals(r.Config.ComputerIp.Trim(), ip, StringComparison.Ordinal));
        if ((renamed || ipChanged) && linked.Any(r => r.Session is not null))
        {
            throw new InvalidOperationException("Bu bilgisayara bağlı reader bağlıyken bilgisayar adı / IP'si değiştirilemez. Önce bağlantıyı kesin.");
        }
        // Not: reader kayıtlarında adı geçen bilgisayar ilk kez aynı adla kaydedilirse aynı bilgisayardır (reader'lar bağlı kalır).
        var saved = Db.SaveComputer(computer with { Name = name, Ip = ip });
        foreach (var r in linked)
        {
            if (!string.Equals(r.Config.ComputerName, name, StringComparison.Ordinal) || !string.Equals(r.Config.ComputerIp.Trim(), ip, StringComparison.Ordinal))
            {
                SaveReader(r.Config with { ComputerName = name, ComputerIp = ip });
            }
        }
        _log.Info($"Bilgisayar kaydedildi: \"{name}\" ({(saved.Role == 0 ? "ana makine" : "saha bilgisayarı")}, IP {(ip.Length > 0 ? ip : "—")}, kimlik {(saved.DeviceId.Length > 0 ? saved.DeviceId : "—")}, " +
                  $"nokta {Engine.Points.FirstOrDefault(p => p.Id == saved.PointId)?.Name ?? "—"})" + (renamed && old is not null ? $"; önceki ad \"{oldName}\"" : "") +
                  (linked.Count > 0 ? $"; {linked.Count} reader kaydındaki bilgisayar bilgisi güncellendi (adres, nokta ve ham okumalar değişmedi)" : "") + ".");
        StructureChanged?.Invoke();
        return GetComputers().First(c => c.Stored && c.Id == saved.Id);
    }

    /// <summary>Bilgisayar kaydını kaldırır. Bağlı reader'ı varsa kaldırılmaz (önce reader'lar silinmeli ya da başka bilgisayara alınmalı).</summary>
    public void DeleteComputer(int computerId)
    {
        EnsureWritable();
        var c = Db.GetComputers().FirstOrDefault(x => x.Id == computerId) ?? throw new ArgumentException("Bilgisayar bulunamadı.");
        int linked = Readers.Count(r => !IsFileReader(r.Config) && SameName(r.Config.ComputerName, c.Name));
        if (linked > 0) throw new InvalidOperationException($"\"{c.Name}\" bilgisayarına bağlı {linked} reader var; önce reader'ları silin ya da başka bilgisayara alın.");
        Db.DeleteComputer(computerId);
        _log.Info($"Bilgisayar kaydı kaldırıldı: \"{c.Name}\" (bağlı reader yoktu).");
        StructureChanged?.Invoke();
    }

    // ===================================================================== bağlantı testi

    /// <summary>
    /// "Bağlantıları Test Et": bilgisayarlar ve reader'lar AYRI denetlenir.
    ///  • Reader: zaten bağlıysa durum bildirilir; değilse yalnızca TCP bağlantısı açılıp kapatılır (reader'a komut GÖNDERİLMEZ).
    ///  • Bilgisayar: bu bilgisayarsa "bu bilgisayar"; IP varsa ping (yalnızca ağ erişimi — merkezi sunucu olmadığından YBT bağlantısı doğrulanmaz).
    ///  • Simülasyon yarışında gerçek ağ testi yapılmaz. Dosya kaynakları (ReaderData / eski program) test edilmez.
    /// </summary>
    public async Task<IReadOnlyList<SetupCheck>> TestSetupConnectionsAsync(TimeSpan timeout, CancellationToken token = default)
    {
        var results = new List<SetupCheck>();
        bool sim = DataClass == DataClass.Sim;
        foreach (var c in GetComputers())
        {
            token.ThrowIfCancellationRequested();
            if (sim)
            {
                results.Add(new SetupCheck("Bilgisayar", c.Name, c.Ip, false, "Simülasyon yarışı — ağ testi yapılmadı."));
                continue;
            }
            if (IsThisComputer(c))
            {
                results.Add(new SetupCheck("Bilgisayar", c.Name, c.Ip.Length > 0 ? c.Ip : Environment.MachineName, true, "Bu bilgisayar (YBT burada çalışıyor)."));
                continue;
            }
            if (c.Ip.Length == 0)
            {
                results.Add(new SetupCheck("Bilgisayar", c.Name, "—", false, "IP girilmemiş; doğrulanmadı."));
                continue;
            }
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(c.Ip, (int)timeout.TotalMilliseconds).WaitAsync(token);
                results.Add(reply.Status == IPStatus.Success
                    ? new SetupCheck("Bilgisayar", c.Name, c.Ip, false, $"Ağda yanıt veriyor ({reply.RoundtripTime} ms). YBT bağlantısı doğrulanmadı (merkezi sunucu yok).")
                    : new SetupCheck("Bilgisayar", c.Name, c.Ip, false, $"Yanıt yok ({reply.Status})."));
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException or ArgumentException or NetworkInformationException)
            {
                results.Add(new SetupCheck("Bilgisayar", c.Name, c.Ip, false, "Ağ testi yapılamadı: " + (ex.InnerException?.Message ?? ex.Message)));
            }
        }
        foreach (var r in Readers.Where(r => !IsFileReader(r.Config)).OrderBy(r => r.Config.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var cfg = r.Config;
            string target = sim ? "simülatör" : $"{cfg.Host}:{cfg.Port}";
            if (sim)
            {
                results.Add(new SetupCheck("Reader", cfg.Name, target, false, "Simülasyon reader'ı — gerçek bağlantı testi yapılmadı."));
                continue;
            }
            if (HasNoAddress(cfg))
            {
                results.Add(new SetupCheck("Reader", cfg.Name, "—", false, "IP adresi tanımlanmadı (cihaz envanteri); test edilmedi."));
                continue;
            }
            if (!cfg.Enabled)
            {
                results.Add(new SetupCheck("Reader", cfg.Name, target, false, "Devre dışı; test edilmedi."));
                continue;
            }
            if (r.State == ConnectionState.Connected)
            {
                // Revizyon 54: bağlı olmak saatin doğru olduğu anlamına gelmez — ışık ortak kuraldan.
                var light = GetReaderLight(r);
                results.Add(new SetupCheck("Reader", cfg.Name, target, true, "Bağlı (canlı bağlantı). " + light.Detail, light.Color));
                continue;
            }
            if (r.Session is not null)
            {
                results.Add(new SetupCheck("Reader", cfg.Name, target, false, "Bağlanmaya çalışıyor; test edilmedi."));
                continue;
            }
            var (ok, message) = await TestConnectionAsync(cfg.Host, cfg.Port, timeout);
            results.Add(new SetupCheck("Reader", cfg.Name, target, ok, ok ? "TCP bağlantısı açıldı (reader'a komut gönderilmedi)." : message));
        }
        // Revizyon 54: ortak Start / Finish (ana makine) reader'ı henüz bağlanmadıysa hazırlık kontrolünde gösterilir (kurulumu engellemez).
        foreach (var g in GetSharedStartFinishGroups().Where(g => g.IsMainFinish && IsMainDirectPoint(g.Point.Id)))
        {
            if (Readers.Any(r => r.Config.PointId == g.Point.Id && r.State == ConnectionState.Connected)) continue;
            results.Add(new SetupCheck("Reader", $"Ortak Start / Finish · {g.Point.Name}", "Ana Makine", false,
                "Reader henüz bağlanmadı — ana ekrandaki \"Reader Ekle\" ile IP adresini girip bağlayın (kurulumu engellemez).", ReaderLightColor.Black));
        }
        _log.Info($"Kurulum bağlantı testi: {results.Count(x => x.Kind == "Bilgisayar")} bilgisayar, {results.Count(x => x.Kind == "Reader")} reader; " +
                  $"doğrulanan {results.Count(x => x.Verified)}. " + string.Join("; ", results.Select(x => $"{x.Kind} {x.Name} ({x.Target}): {x.Message}")));
        return results;
    }

    private static bool IsThisComputer(ComputerInfo c) => IsThisComputer(c.Name, c.Ip);

    /// <summary>Bilgisayar kaydı (ad / IP) YBT'nin çalıştığı bu bilgisayar mı.</summary>
    private static bool IsThisComputer(string name, string ip)
    {
        if (SameName(name, Environment.MachineName)) return true;
        if (ip.Length == 0) return false;
        if (ip is "127.0.0.1" or "::1" || SameName(ip, "localhost")) return true;
        if (!IPAddress.TryParse(ip, out var address)) return false;
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(address));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    // ===================================================================== parkurdan nokta çıkarma uyarısı

    /// <summary>
    /// Parkur kaydedilmeden önce: bu mesafenin parkurundan çıkarılacak ve BAŞKA hiçbir mesafenin parkurunda kalmayacak noktalara atanmış reader'lar.
    /// Nokta yarıştan silinmez, reader ataması ve ham okumalar değişmez; ancak o reader'ın okumaları hiçbir mesafenin sonucuna girmez. Kullanıcıya sorulur.
    /// </summary>
    public IReadOnlyList<(TimingPoint Point, IReadOnlyList<ReaderRuntime> Readers)> ReadersLeftWithoutCourse(int raceId, IReadOnlyList<CourseEditItem> items)
    {
        var before = GetCourse(raceId).Points.Select(e => e.Point).ToList();
        var keep = items.Where(i => i.PointId > 0).Select(i => i.PointId).ToHashSet();
        var result = new List<(TimingPoint, IReadOnlyList<ReaderRuntime>)>();
        foreach (var p in before.Where(p => !keep.Contains(p.Id)))
        {
            if (Engine.Races.Any(r => r.Id != raceId && GetCourse(r.Id).Points.Any(e => e.Point.Id == p.Id))) continue;
            var readers = Readers.Where(r => r.Config.PointId == p.Id).ToList();
            if (readers.Count > 0) result.Add((p, readers));
        }
        return result;
    }

    // ===================================================================== ortak fiziksel nokta

    /// <summary>
    /// Mesafenin parkuruna eklenebilecek ORTAK fiziksel noktalar: başka mesafelerin parkurunda olup bu mesafede olmayan noktalar (Start, TP ya da başka
    /// mesafenin Finish'i — bu mesafede ara nokta olur). Mesafede Start varsa Start adayı gösterilmez.
    /// </summary>
    public IReadOnlyList<TimingPoint> SharedPointCandidates(int raceId)
    {
        var own = GetCourse(raceId).Points;
        bool hasStart = own.Any(e => e.Point.Kind == PointKind.Start);
        var mine = own.Select(e => e.Point.Id).ToHashSet();
        return [.. Engine.Races.Where(r => r.Id != raceId).SelectMany(r => GetCourse(r.Id).Points.Select(e => e.Point))
            .DistinctBy(p => p.Id).Where(p => !mine.Contains(p.Id) && !(hasStart && p.Kind == PointKind.Start))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)];
    }

    /// <summary>
    /// Revizyon 41: başka mesafenin fiziksel noktasını bu mesafenin parkuruna ORTAK nokta olarak ekler (aynı nokta, aynı reader'lar; km bu mesafeye
    /// özeldir). Start en üste (km 0), diğerleri km sırasıyla Finish'ten önceye yerleşir. Mesafe Düzenle kuralları uygulanır; nokta adı / türü değişmez.
    /// </summary>
    public CourseView AddSharedPoint(int raceId, int pointId, int distanceM)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var point = Engine.Points.FirstOrDefault(p => p.Id == pointId) ?? throw new ArgumentException("Nokta bulunamadı.");
        if (SharedPointCandidates(raceId).All(p => p.Id != pointId)) throw new ArgumentException($"\"{point.Name}\" bu mesafeye ortak nokta olarak eklenemez (zaten parkurda ya da başka mesafede kullanılmıyor).");
        var items = GetCourse(raceId).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        var item = new CourseEditItem(point.Id, point.Name, point.Kind, point.Kind == PointKind.Start ? 0 : distanceM);
        if (point.Kind == PointKind.Start) items.Insert(0, item);
        else
        {
            int first = items.Count > 0 && items[0].Kind == PointKind.Start ? 1 : 0;
            int last = Math.Max(first, items.Count - 1);   // Finish en sonda kalır
            int pos = last;
            for (int i = first; i < last; i++)
            {
                if (items[i].DistanceM > distanceM)
                {
                    pos = i;
                    break;
                }
            }
            items.Insert(pos, item);
        }
        if (ValidateDistanceCourse(raceId, items, race.DistanceM) is { } error) throw new ArgumentException(error);
        var saved = SaveCourse(raceId, items);
        _log.Info($"Ortak nokta eklendi: \"{point.Name}\" → {race.Name} ({distanceM / 1000.0:0.###} km). Nokta ve reader'ları diğer mesafelerle ortak; ham okumalar değişmedi.");
        return saved;
    }

    // ===================================================================== özet

    /// <summary>Kurulum özeti; her adımın durumu yarışın güncel verisinden hesaplanır (yalnızca okur).</summary>
    public SetupSummary GetSetupSummary()
    {
        var state = GetSetupState();
        var skipped = state?.Skipped.ToHashSet() ?? [];
        var races = Engine.Races.ToList();
        var athletes = Engine.Athletes.ToList();
        var items = new List<SetupItem>();
        string T(SetupStep s) => SetupStepTitles[(int)s];

        // 1) Yarış bilgileri
        {
            var date = EventDate;
            // Revizyon 43-C: ad ve tarih zorunlu; organizasyon isteğe bağlı.
            items.Add(date is null || Name.Trim().Length == 0
                ? new SetupItem(SetupStep.RaceInfo, T(SetupStep.RaceInfo), SetupStatus.Missing, true, Name.Trim().Length == 0 ? "Yarış adı girilmemiş." : $"\"{Name}\" — yarış tarihi girilmemiş.")
                : new SetupItem(SetupStep.RaceInfo, T(SetupStep.RaceInfo), SetupStatus.Done, true,
                    $"\"{Name}\", {date:dd.MM.yyyy}" + (Organization.Length > 0 ? $", {Organization}" : "")));
        }

        // 2) Tag List
        {
            var approvals = Db.GetTagListApprovals();
            var files = Db.GetTagListFiles();
            int withChip = athletes.Count(a => a.ChipId.Length > 0);
            if (approvals.Count > 0)
            {
                var last = approvals[^1];
                string file = files.FirstOrDefault(f => f.Id == last.FileId)?.FileName ?? "Tag List";
                items.Add(new SetupItem(SetupStep.TagList, T(SetupStep.TagList), SetupStatus.Done, true, $"Onaylandı: {file} — {withChip:N0} chip'li kayıt ({TagListSummaryText(last.Summary)})."));
            }
            else if (files.Count > 0)
            {
                items.Add(new SetupItem(SetupStep.TagList, T(SetupStep.TagList), SetupStatus.Missing, true, $"\"{files[^1].FileName}\" yüklendi ama doğrulanıp onaylanmadı."));
            }
            else if (withChip > 0)
            {
                items.Add(new SetupItem(SetupStep.TagList, T(SetupStep.TagList), SetupStatus.Done, true, $"{withChip:N0} sporcunun chip'i mevcut (önceki kayıt / eski yarış)."));
            }
            else
            {
                items.Add(new SetupItem(SetupStep.TagList, T(SetupStep.TagList), SetupStatus.NotConfigured, true, "Tag List yüklenmedi."));
            }
        }

        // 3) StartList
        {
            // Revizyon 43-C: StartList zorunlu. Mesafesi olmayan (boş / hatalı mesafe) ya da chip'i olmayan kayıtlı sporcu çözülmemiş hatadır;
            // StartList'te olmayan Tag List göğüs numaraları (yedek chip olabilir) yalnızca uyarıdır.
            int registered = athletes.Count(a => !a.IsUnregistered);
            var noRace = athletes.Where(a => !a.IsUnregistered && a.RaceId == Race.Unassigned).Select(a => a.Bib).ToList();
            var noChip = athletes.Where(a => !a.IsUnregistered && a.ChipId.Length == 0).Select(a => a.Bib).ToList();
            int unregistered = athletes.Count(a => a.IsUnregistered);
            if (registered == 0)
            {
                items.Add(new SetupItem(SetupStep.StartList, T(SetupStep.StartList), SetupStatus.NotConfigured, true, "StartList yüklenmedi."));
            }
            else if (noRace.Count > 0 || noChip.Count > 0)
            {
                var errors = new List<string>();
                if (noRace.Count > 0) errors.Add($"{noRace.Count:N0} sporcunun mesafesi boş / hatalı (göğüs no {Bibs(noRace)})");
                if (noChip.Count > 0) errors.Add($"{noChip.Count:N0} sporcunun chip eşleşmesi yok (göğüs no {Bibs(noChip)})");
                items.Add(new SetupItem(SetupStep.StartList, T(SetupStep.StartList), SetupStatus.Missing, true,
                    $"{registered:N0} kayıtlı sporcu; çözülmemiş hata: {string.Join("; ", errors)}. StartList'i düzeltip yeniden yükleyin."));
            }
            else
            {
                var notes = new List<string> { $"{registered:N0} kayıtlı sporcu" };
                if (unregistered > 0) notes.Add($"{unregistered:N0} Tag List göğüs no StartList'te yok (yedek chip olabilir)");
                items.Add(new SetupItem(SetupStep.StartList, T(SetupStep.StartList), unregistered > 0 ? SetupStatus.Warning : SetupStatus.Done, true, string.Join(", ", notes) + "."));
            }
        }

        // 4) Mesafeler ve parkurlar
        {
            // Revizyon 43-B: mesafeler yalnızca StartList'ten oluşur; StartList yüklenmeden adım tamamlanmış gösterilmez.
            var issues = GetStartListDistanceIssues();
            string issueText = issues.Any ? " StartList: " + issues.Text() + "." : "";
            if (athletes.All(a => a.IsUnregistered))
            {
                items.Add(new SetupItem(SetupStep.Distances, T(SetupStep.Distances), SetupStatus.NotConfigured, true,
                    "StartList yüklenmedi; mesafeler StartList'teki mesafe bilgisinden oluşturulur."));
            }
            else if (races.Count == 0)
            {
                items.Add(new SetupItem(SetupStep.Distances, T(SetupStep.Distances), SetupStatus.NotConfigured, true,
                    "StartList'te geçerli mesafe bilgisi yok." + issueText));
            }
            else if (races.Where(r => r.DistanceM <= 0).Select(r => r.Name).ToList() is { Count: > 0 } unverified)
            {
                items.Add(new SetupItem(SetupStep.Distances, T(SetupStep.Distances), SetupStatus.Missing, true,
                    $"Parkur uzunluğu (m) girilmemiş / doğrulanmamış: {string.Join(", ", unverified)} (Düzenle → Parkur uzunluğu)." + issueText));
            }
            else
            {
                // Revizyon 43-C: parkur hataları (uzunluk, Start 0 m, sıra, eksik / aşan kontrol noktası metresi, Finish = uzunluk) zorunlu eksiktir.
                var problems = races.Select(r => DistanceSetupProblem(r.Id) is { } p ? $"{r.Name}: {p}" : null).OfType<string>().ToList();
                string list = string.Join(", ", races.Select(r => $"{r.Name} ({MetreInput.Display(r.DistanceM)})"));
                items.Add(problems.Count > 0
                    ? new SetupItem(SetupStep.Distances, T(SetupStep.Distances), SetupStatus.Missing, true,
                        $"{races.Count} mesafe; hatalı parkur: {string.Join("; ", problems.Take(4))}{(problems.Count > 4 ? $"; {problems.Count - 4} mesafe daha" : "")}." + issueText)
                    : new SetupItem(SetupStep.Distances, T(SetupStep.Distances), issues.Any ? SetupStatus.Warning : SetupStatus.Done, true, $"{races.Count} mesafe: {list}." + issueText));
            }
        }

        // 5) Bilgisayarlar ve reader'lar. Revizyon 43-C: zorunlu = parkurlarda kullanılan her noktanın en az bir reader KAYDI (canlı ya da dosya / çevrimdışı),
        // reader'ın bağlı olduğu bilgisayar tanımlı, tek ana makine. Reader'ın fiziksel olarak bağlı olmaması (çevrimdışı yarış) eksik SAYILMAZ.
        var live = Readers.Where(r => !IsFileReader(r.Config)).ToList();
        var computers = GetComputers();
        int connected = live.Count(r => r.State == ConnectionState.Connected);
        {
            var all = Readers.ToList();
            // Revizyon 44: sorunlar kurulum ağacından (Mesafe → Nokta → Bilgisayar → Reader) — ekranla aynı kaynak.
            var tree = GetDeviceTree();
            var outside = tree.Outside.Where(r => r.Config.PointId != 0).Select(r => r.Config.Name).ToList();
            var errors = new List<string>();
            if (races.Count == 0) errors.Add("önce mesafeler ve parkurlar tanımlanmalı");
            var problems = tree.AllProblems();
            if (problems.Count > 0) errors.Add(string.Join("; ", problems.Take(6)) + (problems.Count > 6 ? $"; {problems.Count - 6} sorun daha" : ""));
            var notes = new List<string> { $"{computers.Count} bilgisayar, {all.Count} reader" };
            if (outside.Count > 0) notes.Add("hiçbir parkurda olmayan noktaya atanmış reader: " + string.Join(", ", outside));
            if (live.Count > 0 && connected == 0) notes.Add("çevrimdışı (bağlantı gerekmez)");
            int noAddress = live.Count(r => HasNoAddress(r.Config));
            if (noAddress > 0) notes.Add($"{noAddress} reader'ın IP adresi henüz tanımlanmadı");
            // Revizyon 54: ortak Start / Finish ana makineye bağlı; reader'ı ana ekrandan bağlanır — bağlanmamış olması engellemez, uyarı olarak görünür.
            var pending = GetSharedStartFinishGroups().Where(g => g.IsMainFinish && IsMainDirectPoint(g.Point.Id)
                && !live.Any(r => r.Config.PointId == g.Point.Id && r.State == ConnectionState.Connected)).ToList();
            foreach (var g in pending) notes.Add($"ortak Start / Finish ({g.Point.Name}) Ana Makine'de — reader henüz bağlanmadı (ana ekrandan Reader Ekle)");
            items.Add(errors.Count > 0
                ? new SetupItem(SetupStep.Readers, T(SetupStep.Readers), all.Count == 0 ? SetupStatus.NotConfigured : SetupStatus.Missing, true,
                    string.Join("; ", errors) + ".")   // Revizyon 46: eksikte yalnızca eksikler (kısa)
                : new SetupItem(SetupStep.Readers, T(SetupStep.Readers), outside.Count > 0 || pending.Count > 0 ? SetupStatus.Warning : SetupStatus.Done, true, string.Join("; ", notes) + "."));
        }

        // 6) Zamanlama
        {
            var problems = new List<string>();
            foreach (var r in races)
            {
                if (r.Layout == StartFinishLayout.Shared && r.MinLapSeconds <= 0) problems.Add($"{r.Name}: ortak Start/Finish halısı Min Lap Time ister");
                if (r.MaxLapSeconds > 0 && r.MinLapSeconds > 0 && r.MaxLapSeconds < r.MinLapSeconds) problems.Add($"{r.Name}: Max Lap Min Lap'ten küçük");
            }
            string detail = races.Count == 0 ? "Önce mesafe tanımlanmalı."
                : string.Join("; ", races.Select(r => $"{r.Name}: {(r.LapType == LapType.LapTime ? "Lap Time" : "Cumulative")}, {(r.SplitBase == SplitBase.Mat ? "Mat" : "Gun")}, " +
                    $"Start penceresi {StartWindowText((int)Engine.StartWindowOf(r.Id).TotalSeconds)}"));
            items.Add(new SetupItem(SetupStep.Timing, T(SetupStep.Timing),
                races.Count == 0 ? SetupStatus.NotConfigured : problems.Count > 0 ? SetupStatus.Missing : SetupStatus.Done,
                true, problems.Count > 0 ? string.Join("; ", problems) + "." : detail + "."));
        }

        // 7) Ödül kuralları. Revizyon 43-C: her mesafe için açık seçim zorunlu — kural ya da "Ödül yok" (tüm sayılar 0 olan kural kaydı).
        {
            var defined = races.Where(r => GetAwardRules(r.Id) is not null).ToList();
            var undefined = races.Where(r => defined.All(d => d.Id != r.Id)).Select(r => r.Name).ToList();
            items.Add(new SetupItem(SetupStep.Awards, T(SetupStep.Awards),
                races.Count == 0 ? SetupStatus.NotConfigured : undefined.Count == 0 ? SetupStatus.Done : SetupStatus.Missing, true,
                races.Count == 0 ? "Önce mesafe tanımlanmalı."
                : undefined.Count == 0 ? string.Join("; ", defined.Select(r => AwardText(r)))
                : (defined.Count > 0 ? string.Join("; ", defined.Select(r => AwardText(r))) + ". " : "") +
                  $"Seçim yapılmadı: {string.Join(", ", undefined)} — ödül sayılarını girin ya da \"Ödül yok\" seçin."));
        }

        int checkpoints = races.SelectMany(r => GetCourse(r.Id).Points).Where(e => e.Point.Kind == PointKind.Checkpoint).Select(e => e.Point.Id).Distinct().Count();
        return new SetupSummary(items, athletes.Count, races.Count, checkpoints, computers.Count, live.Count, connected,
            StartWindowText((int)Engine.StartWindow.TotalSeconds), live.Count == 0 || connected == 0);

        string AwardText(Race r)
        {
            var a = GetAwardRules(r.Id)!;
            var parts = new List<string>();
            if (a.Overall > 0) parts.Add($"genel {a.Overall}");
            if (a.Male > 0) parts.Add($"erkek {a.Male}");
            if (a.Female > 0) parts.Add($"kadın {a.Female}");
            if (a.AgeCategory > 0) parts.Add($"yaş kat. {a.AgeCategory}");
            if (a.Group > 0) parts.Add($"grup {a.Group}");
            return $"{r.Name}: {(parts.Count > 0 ? string.Join(", ", parts) : "ödül yok")} ({(AwardOnMat(r.Id) ? "Mat" : "Gun")})";
        }
    }

    /// <summary>Tag List onay özetini (kayıt=…;benzersiz=…) okunur metne çevirir.</summary>
    public static string TagListSummaryText(string summary)
    {
        var map = summary.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.Ordinal);
        string V(string k) => map.TryGetValue(k, out var v) ? v : "?";
        return $"toplam {V("kayıt")}, benzersiz chip {V("benzersiz")}, tekrar eden {V("tekrar_eden_chip")}, geçersiz {V("geçersiz")}";
    }
}
