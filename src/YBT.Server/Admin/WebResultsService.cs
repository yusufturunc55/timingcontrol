using System.Globalization;

namespace Ybt.Server.Admin;

/// <summary>
/// Revizyon 91: merkezi sonuç veritabanı ve herkese açık web sonuç sayfası.
/// <list type="bullet">
/// <item>Sayısal web yarış kimliği yarışın İLK sonuç gönderiminde sunucuda verilir (1001'den, tekrar kullanılmaz); yeniden gönderim aynı kimliği korur.</item>
/// <item>Sonuç gönderimi saha görevlerini, yarış durumunu ve resmi startları DEĞİŞTİRMEZ (geçmiş yarış gönderimi sahadaki aktif yarışı etkilemez).</item>
/// <item>Eski revizyon yeni düzeltmenin üzerine yazılmaz.</item>
/// <item>Herkese açık sorgu yalnızca yayındaki (geçici / kesin) yarışı ve yayınlanabilir alanları verir: il / ilçe, sporcu anahtarı YOK.</item>
/// </list>
/// </summary>
public sealed class WebResultsService(IAdminStore store, TimeProvider time, ILogger<WebResultsService> log)
{
    public const int MaxAthletes = 60_000;
    public const int MaxSplits = 200;

    public static readonly IReadOnlySet<string> Statuses = new HashSet<string>(StringComparer.Ordinal) { "registered", "running", "finished", "dnf", "dns", "dq" };

    public static readonly IReadOnlySet<string> Sources = new HashSet<string>(StringComparer.Ordinal) { "", "chip", "manual", "recalculated", "estimated" };

    public static readonly IReadOnlySet<string> Verifications = new HashSet<string>(StringComparer.Ordinal) { "", "ok", "review", "invalid" };

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public static string Code(WebPublication p) => p switch { WebPublication.Provisional => "provisional", WebPublication.Final => "final", _ => "hidden" };

    public static string Name(WebPublication p) => p switch { WebPublication.Provisional => "Geçici sonuç", WebPublication.Final => "Kesin sonuç", _ => "Yayında değil" };

    public static WebPublication Parse(string? code) => code switch
    {
        "hidden" => WebPublication.Hidden,
        "provisional" => WebPublication.Provisional,
        "final" => WebPublication.Final,
        _ => throw new AdminValidationException("Yayın durumu geçersiz (hidden / provisional / final)."),
    };

    // ===================================================================== YBT.exe: sonuç gönderimi

    public async Task<WebSaveResult> UploadAsync(string uid, WebResultsUpload req, string by, string clientIp, CancellationToken ct)
    {
        uid = Guid.TryParse(uid, out var g) && g != Guid.Empty ? g.ToString("D") : throw new AdminValidationException("Yarış kimliği geçersiz.");
        var race = await store.FindRaceAsync(uid, ct).ConfigureAwait(false)
            ?? throw new StoreNotFoundException("Yarış merkezi sunucuda yok; önce yarış tanımı gönderilmeli.");
        var data = Validate(uid, req);
        var counts = CountsOf(data);
        var now = Now;
        var r = await store.SaveWebResultsAsync(race.Id, data, counts, now, new AuditEntry(0, now, by, "web-sonuc-gonderildi", race.Name,
            $"Revizyon {data.Revision}: {data.Distances.Count} mesafe, {counts.Athletes} sporcu, {counts.Started} start, {counts.Finished} finish.", clientIp, true), ct)
            .ConfigureAwait(false);
        if (r.Accepted && req.Name is not null && !race.IsLive)
        {
            // Yarış adı / tarihi değişti: yalnızca başlık bilgisi (durum, tanım, saha görevleri DEĞİŞMEZ; etkin / süren yarışta hiç dokunulmaz).
            var (name, date, organization) = RaceService.Header(req.Name, req.Date, req.Organization);
            if (name != race.Name || date != race.RaceDate || organization != race.Organization)
                await store.SaveRaceAsync(race with { Name = name, RaceDate = date, Organization = organization }, new AuditEntry(0, now, by, "yaris-bilgisi-guncellendi", name,
                    $"Web sonuç gönderimi: önceki ad \"{race.Name}\", tarih {race.RaceDate}. Durum ve saha görevleri değişmedi; web ID {r.Race.WebId} aynı.", clientIp, true), ct).ConfigureAwait(false);
        }
        if (r.Accepted) log.LogInformation("Web sonuçları kaydedildi: yarış {WebId} revizyon {Revision}, {Athletes} sporcu.", r.Race.WebId, data.Revision, counts.Athletes);
        else log.LogInformation("Web sonuçları: yarış {WebId} için eski revizyon {Revision} yok sayıldı (kayıtlı {Stored}).", r.Race.WebId, data.Revision, r.Race.ResultsRevision);
        return r;
    }

    public static WebCounts CountsOf(WebResultsUpload data)
    {
        int finished = data.Athletes.Count(a => a.Status == "finished" && a.GunMs is not null);
        int started = data.Athletes.Count(a => a.Status is "running" or "finished" or "dnf" or "dq" && (a.GunMs is not null || a.Splits.Any(s => s.GunMs is not null && s.Source != "estimated")));
        return new WebCounts(data.Athletes.Count, started, finished);
    }

    private static WebResultsUpload Validate(string uid, WebResultsUpload req)
    {
        if (req.Revision <= 0) throw new AdminValidationException("Sonuç revizyonu geçersiz.");
        var distances = req.Distances ?? [];
        var athletes = req.Athletes ?? [];
        if (distances.Count is 0 or > 50) throw new AdminValidationException("Yarışta 1–50 mesafe olmalı.");
        if (athletes.Count > MaxAthletes) throw new AdminValidationException($"En çok {MaxAthletes} sporcu gönderilebilir.");
        var dlist = new List<WebDistance>();
        foreach (var d in distances)
        {
            var points = (d.Points ?? []).Select(p => new WebPoint(Sub(uid, p.Uid), AuthService.Clean(p.Name, 100, "Nokta adı"),
                p.Role is "start" or "checkpoint" or "finish" ? p.Role : throw new AdminValidationException("Nokta rolü geçersiz."), Meters(p.Meters))).ToList();
            if (points.Count > MaxSplits) throw new AdminValidationException("Mesafede çok fazla nokta var.");
            dlist.Add(new WebDistance(Sub(uid, d.Uid), AuthService.Clean(d.Name, 100, "Mesafe adı"), Meters(d.Meters), Time(d.OfficialStart), points));
        }
        if (dlist.Select(d => d.Uid).Distinct(StringComparer.Ordinal).Count() != dlist.Count) throw new AdminValidationException("Aynı mesafe iki kez gönderildi.");
        var known = dlist.Select(d => d.Uid).ToHashSet(StringComparer.Ordinal);
        var alist = new List<WebAthlete>(athletes.Count);
        foreach (var a in athletes)
        {
            string key = AuthService.Clean(a.Key, 40, "Sporcu anahtarı");
            if (key.Length == 0) throw new AdminValidationException("Sporcu anahtarı boş olamaz.");
            string distance = a.DistanceUid is { Length: > 0 } du ? Sub(uid, du) : "";
            if (distance.Length > 0 && !known.Contains(distance)) throw new AdminValidationException("Sporcunun mesafesi gönderilen mesafeler arasında yok.");
            var splits = (a.Splits ?? []).Select(s => new WebSplit(Sub(uid, s.PointUid), Ms(s.GunMs), Pick(s.Source, Sources, "Geçiş kaynağı"))).ToList();
            if (splits.Count > MaxSplits) throw new AdminValidationException("Sporcuda çok fazla geçiş var.");
            alist.Add(new WebAthlete(key, AuthService.Clean(a.SeqNo, 20, "Sıra no"), AuthService.Clean(a.Bib, 20, "Göğüs no"),
                AuthService.Clean(a.FirstName, 100, "Ad"), AuthService.Clean(a.MiddleName, 100, "İkinci ad"), AuthService.Clean(a.LastName, 100, "Soyad"),
                AuthService.Clean(a.Gender, 10, "Cinsiyet"), distance, AuthService.Clean(a.Club, 150, "Kulüp"), AuthService.Clean(a.Category, 60, "Kategori"),
                AuthService.Clean(a.Country, 60, "Ülke"), AuthService.Clean(a.City, 60, "İl"), AuthService.Clean(a.Town, 60, "İlçe"),
                Pick(a.Status, Statuses, "Sporcu durumu"), Ms(a.GunMs), Ms(a.MatMs), Pick(a.FinishSource, Sources, "Finish kaynağı"),
                Rank(a.RankOverall), Rank(a.RankGender), Rank(a.RankCategory), Pick(a.Verification, Verifications, "Doğrulama durumu"), splits));
        }
        if (alist.Select(a => a.Key).Distinct(StringComparer.Ordinal).Count() != alist.Count) throw new AdminValidationException("Aynı sporcu iki kez gönderildi.");
        return new WebResultsUpload(req.Revision, dlist, alist);
    }

    private static string Sub(string raceUid, string? uid) =>
        uid is { Length: > 0 and <= 64 } && uid.StartsWith(raceUid + "/", StringComparison.OrdinalIgnoreCase) && uid.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '/')
            ? uid.ToLowerInvariant() : throw new AdminValidationException("Mesafe / kontrol noktası kimliği geçersiz.");

    private static double Meters(double m) => double.IsFinite(m) && m is >= 0 and <= 1_000_000 ? m : throw new AdminValidationException("Metre değeri geçersiz.");

    private static long? Ms(long? v) => v is null or (>= 0 and <= 30L * 24 * 3600 * 1000) ? v : throw new AdminValidationException("Derece değeri geçersiz.");

    private static int? Rank(int? v) => v is null or (> 0 and <= MaxAthletes) ? v : throw new AdminValidationException("Sıralama değeri geçersiz.");

    private static string Pick(string? v, IReadOnlySet<string> allowed, string label) =>
        allowed.Contains(v ?? "") ? v ?? "" : throw new AdminValidationException($"{label} geçersiz.");

    private static string? Time(string? v) =>
        v is null || v.Length == 0 ? null
        : DateTime.TryParseExact(v, "yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? v
        : throw new AdminValidationException("Resmi start zamanı geçersiz.");

    // ===================================================================== yönetim

    public async Task<IReadOnlyList<object>> ListAsync(CancellationToken ct)
    {
        var races = await store.ListRacesAsync(ct).ConfigureAwait(false);
        var web = (await store.ListWebRacesAsync(ct).ConfigureAwait(false)).ToDictionary(w => w.RaceId);
        return [.. races.Select(r =>
        {
            var w = web.GetValueOrDefault(r.Id);
            return (object)new
            {
                webId = w?.WebId, raceUid = r.RaceUid, name = r.Name, date = r.RaceDate, organization = r.Organization,
                distances = r.Definition.Distances.Select(d => d.Name),
                athletes = w?.Athletes, started = w?.Started, finished = w?.Finished,
                state = RaceService.Code(r.State), stateName = RaceService.Name(r.State),
                publication = Code(w?.Publication ?? WebPublication.Hidden), publicationName = Name(w?.Publication ?? WebPublication.Hidden),
                resultsRevision = w?.ResultsRevision ?? 0, resultsUtc = w?.ResultsUtc, publishedUtc = w?.PublishedUtc,
                updatedUtc = w is null ? r.UploadedUtc : (w.UpdatedUtc > r.UploadedUtc ? w.UpdatedUtc : r.UploadedUtc),
            };
        })];
    }

    public async Task<WebRace> SetPublicationAsync(long webId, string? code, string by, string clientIp, CancellationToken ct)
    {
        var target = Parse(code);
        var w = await store.GetWebRaceAsync(webId, ct).ConfigureAwait(false) ?? throw new StoreNotFoundException("Web yarış kimliği bulunamadı.");
        if (target != WebPublication.Hidden && w.ResultsRevision == 0)
            throw new StoreConflictException("Bu yarışın sonuçları henüz gönderilmedi; yayına alınamaz.");
        var race = await store.GetRaceAsync(w.RaceId, ct).ConfigureAwait(false);
        var now = Now;
        return await store.SetWebPublicationAsync(webId, target, now, new AuditEntry(0, now, by, "web-yayin-durumu", race?.Name ?? webId.ToString(CultureInfo.InvariantCulture),
            $"Web {webId}: {Name(w.Publication)} → {Name(target)}. Kayıtlar silinmedi.", clientIp, true), ct).ConfigureAwait(false);
    }

    // ===================================================================== herkese açık (salt okunur)

    /// <summary>Yayındaki yarışın yayınlanabilir sonuçları; yayında değilse ya da yoksa null.</summary>
    public async Task<object?> PublicAsync(long webId, CancellationToken ct)
    {
        var w = await store.GetWebRaceAsync(webId, ct).ConfigureAwait(false);
        if (w is null || w.Publication == WebPublication.Hidden) return null;
        var race = await store.GetRaceAsync(w.RaceId, ct).ConfigureAwait(false);
        var data = await store.GetWebResultsAsync(w.RaceId, ct).ConfigureAwait(false);
        if (race is null || data is null) return null;
        // İç (merkezi) yarış kimliği herkese açık yanıta yazılmaz: alt kimliklerin yalnızca yarış içi kısmı ("d1", "p2").
        static string L(string uid) => uid[(uid.LastIndexOf('/') + 1)..];
        return new
        {
            webId = w.WebId, name = race.Name, date = race.RaceDate, organization = race.Organization,
            publication = Code(w.Publication), publicationName = Name(w.Publication), updatedUtc = w.ResultsUtc,
            distances = data.Distances.Select(d => new
            {
                uid = L(d.Uid), name = d.Name, meters = d.Meters, officialStart = d.OfficialStart,
                points = d.Points.Select(p => new { uid = L(p.Uid), name = p.Name, role = p.Role, meters = p.Meters }),
            }),
            // Yayınlanabilir alanlar: il / ilçe ve sporcu anahtarı yazılmaz.
            athletes = data.Athletes.Select(a => new
            {
                bib = a.Bib, firstName = a.FirstName, middleName = a.MiddleName, lastName = a.LastName, gender = a.Gender, distance = L(a.DistanceUid),
                club = a.Club, category = a.Category, country = a.Country, status = a.Status, gunMs = a.GunMs, matMs = a.MatMs, finishSource = a.FinishSource,
                rankOverall = a.RankOverall, rankGender = a.RankGender, rankCategory = a.RankCategory, verification = a.Verification,
                splits = a.Splits.Select(s => new { point = L(s.PointUid), gunMs = s.GunMs, source = s.Source }),
            }),
        };
    }
}
