using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 60: merkezi envanter senkronizasyonunun durumu (arayüzde gösterilir).</summary>
public enum CentralSyncStatus
{
    /// <summary>Sunucu adresi ya da API anahtarı yok — yalnızca yerel envanter.</summary>
    NotConfigured,
    /// <summary>Adres ve anahtar var, bu oturumda henüz senkronize edilmedi.</summary>
    NotSynced,
    /// <summary>Senkronizasyon sürüyor.</summary>
    Running,
    /// <summary>Son deneme başarılı (yeni içerik ya da HTTP 304 — değişiklik yok).</summary>
    Ok,
    /// <summary>Sunucuya ulaşılamadı / zaman aşımı / bağlantı yarıda kesildi — önbellek korunur.</summary>
    Unreachable,
    /// <summary>Anahtar geçersiz ya da iptal edilmiş (HTTP 401 / 403) — önbellek korunur.</summary>
    Unauthorized,
    /// <summary>Yanıt YBT envanteri değil ya da doğrulanamadı — önbellek korunur.</summary>
    InvalidResponse,
}

/// <summary>Revizyon 60: senkronizasyon durumu (salt okunur anlık görüntü).</summary>
/// <param name="CacheState">Yerel önbellek: "yok", "sağlam (… itibarıyla)" ya da okunamama nedeni.</param>
public sealed record CentralSyncState(
    CentralSyncStatus Status, string Message, string ServerUrl, DateTime? LastAttemptUtc, DateTime? LastSuccessUtc,
    int Computers, int Readers, bool HasCache, string CacheState, bool HasKey)
{
    public static readonly CentralSyncState Initial = new(CentralSyncStatus.NotConfigured, "Merkezi sunucu tanımlı değil — yalnızca yerel envanter.", "", null, null, 0, 0, false, "yok", false);

    /// <summary>Revizyon 61: önbellekteki envanterin sunucu revizyon numarası (önbellek yoksa null).</summary>
    public long? Revision { get; init; }

    /// <summary>Revizyon 61: önbellek içeriğinin sunucu özeti (değişiklik algılama; önbellek yoksa boş).</summary>
    public string ContentSha256 { get; init; } = "";

    /// <summary>Revizyon 61: "Senkronize ediliyor" sırasında ışık bir önceki sonuca göre kalır (otomatik senkronizasyonda yanıp sönmez).</summary>
    public CentralSyncStatus PreviousStatus { get; init; } = CentralSyncStatus.NotConfigured;

    /// <summary>
    /// Revizyon 61: sunucu / envanter güncelliği ışığı (fiziksel cihaz bağlantısından BAĞIMSIZ). Yeşil: envanter bu oturumda sunucudan doğrulandı.
    /// Turuncu: sunucuya erişilemiyor / doğrulanamadı, son sağlam önbellek kullanılıyor. Kırmızı: erişilemiyor ve kullanılabilir önbellek yok.
    /// Gri: merkezi sunucu / anahtar yapılandırılmadı.
    /// </summary>
    public CentralInventoryLight Light
    {
        get
        {
            var status = Status == CentralSyncStatus.Running ? PreviousStatus : Status;
            return status switch
            {
                CentralSyncStatus.Ok when HasCache => CentralInventoryLight.Green,
                CentralSyncStatus.NotConfigured when !HasCache => CentralInventoryLight.Gray,
                CentralSyncStatus.NotSynced or CentralSyncStatus.Running when !HasCache => CentralInventoryLight.Gray,
                _ => HasCache ? CentralInventoryLight.Orange : CentralInventoryLight.Red,
            };
        }
    }

    /// <summary>Çalışma şekli (arayüz): yalnızca yerel / yerel + merkezi (güncel) / yerel + merkezi (son sağlam önbellek).</summary>
    public string Mode => !HasCache ? "Yalnızca yerel envanter"
        : Status == CentralSyncStatus.Ok ? "Yerel + merkezi envanter (güncel)"
        : "Yerel + merkezi envanter (son sağlam önbellekten — sunucuya şu an ulaşılamıyor / doğrulanamadı)";
}

/// <summary>Revizyon 61: merkezi envanter ışığı (sunucu + önbellek güncelliği; cihazların fiziksel bağlantısı DEĞİL).</summary>
public enum CentralInventoryLight
{
    Gray,
    Green,
    Orange,
    Red,
}

/// <summary>Revizyon 60: tek senkronizasyonun sonucu.</summary>
public sealed record CentralSyncResult(CentralSyncStatus Status, string Message, bool Changed);

/// <summary>
/// Revizyon 60: Web Admin'deki merkezi bilgisayar / reader envanterini YBT.exe'ye çeker (<c>GET /api/v1/inventory/snapshot</c>, salt okunur
/// <c>inventory:read</c> API anahtarı, <c>Authorization: Bearer</c>). Kurallar:
///  • Aynı anda TEK senkronizasyon (ikinci çağrı süren işi bekler; yeni istek açılmaz).
///  • Gereksiz aktarım yok: <c>If-None-Match</c> + ETag → HTTP 304'te içerik indirilmez.
///  • Yalnızca TAM ve DOĞRULANMIŞ yanıt önbelleğe yazılır (atomik). Ulaşılamayan sunucu, zaman aşımı, yarıda kesilen bağlantı, geçersiz / iptal
///    edilmiş anahtar, bozuk yanıt → mevcut sağlam önbellek SİLİNMEZ, değişmez.
///  • Önbellek sunucu adresine göre ayrı dosya (farklı sunucular karışmaz).
///  • Yarış veritabanlarına, reader bağlantılarına, ham okumalara DOKUNMAZ; yarışlar seçildikleri andaki cihaz bilgisini kendi kayıtlarında tutar.
///  • Anahtar günlüğe yazılmaz; hata metinlerinde de bulunmaz.
/// Başarılı senkronizasyon fiziksel cihaz bağlantısı anlamına gelmez ("çevrimiçi" gösterilmez).
/// </summary>
public sealed class CentralInventorySync(string appRoot, AppLog? log = null, Func<HttpMessageHandler>? handlerFactory = null)
{
    public const string SnapshotPath = "api/v1/inventory/snapshot";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);
    /// <summary>Envanter yanıtının üst sınırı (bozuk / yanlış sunucuya karşı).</summary>
    public const long MaxResponseBytes = 16 * 1024 * 1024;

    private readonly Lock _gate = new();
    private Task<CentralSyncResult>? _running;
    private string? _runningUrl;

    public string AppRoot { get; } = appRoot;

    /// <summary>Revizyon 70: testte sahte HTTP işleyicisi (cihaz durumu isteği de kullanır).</summary>
    public Func<HttpMessageHandler>? HandlerFactory => handlerFactory;

    public CentralSecretStore Secrets { get; } = new(Path.Combine(appRoot, CentralSecretStore.FileName));

    public CentralSyncState State { get; private set; } = CentralSyncState.Initial;

    /// <summary>Durum değişti (iş parçacığı havuzundan çağrılabilir — arayüz kendi iş parçacığına aktarmalı).</summary>
    public event Action<CentralSyncState>? StateChanged;

    /// <summary>Senkronizasyon tamamlandı ve önbellek içeriği değişti (yeni seçimlerde kullanılır; açık yarışlar etkilenmez).</summary>
    public event Action? InventoryChanged;

    public bool IsRunning { get { lock (_gate) return _running is { IsCompleted: false }; } }

    public string CacheFile(string serverUrl) => CentralInventoryCache.FileFor(AppRoot, serverUrl);

    /// <summary>Bu sunucunun son sağlam önbelleği (yoksa / okunamıyorsa null — dosyaya dokunulmaz).</summary>
    public CentralInventoryCache? LoadCache(string serverUrl, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(serverUrl)) return null;
        return CentralInventoryCache.Load(CacheFile(serverUrl), serverUrl, out problem);
    }

    /// <summary>Sunucu adresi değişince / açılışta / anahtar kaydedilince durumu önbellekten kurar (ağ isteği yok).</summary>
    public CentralSyncState Refresh(string serverUrl)
    {
        string url = (serverUrl ?? "").Trim().TrimEnd('/');
        bool same = string.Equals(State.ServerUrl, url, StringComparison.OrdinalIgnoreCase) && State.Status is not (CentralSyncStatus.NotConfigured or CentralSyncStatus.NotSynced);
        var state = BuildState(url, CentralSyncStatus.NotConfigured, null, null);
        if (url.Length > 0 && state.HasKey)
        {
            state = same ? state with { Status = State.Status, Message = State.Message }
                : state with { Status = CentralSyncStatus.NotSynced, Message = state.HasCache ? "Bu oturumda henüz senkronize edilmedi; son sağlam önbellek kullanılıyor." : "Henüz senkronize edilmedi." };
        }
        Publish(state);
        return state;
    }

    /// <summary>
    /// Senkronizasyon. Aynı sunucu için süren iş varsa ONU bekler (ikinci istek açılmaz). Hata fırlatmaz; sonuç ve <see cref="State"/> döner.
    /// <paramref name="reason"/> yalnızca günlük içindir ("açılış", "elle", "yeni yarış öncesi", "otomatik").
    /// </summary>
    public Task<CentralSyncResult> SyncAsync(string serverUrl, string reason, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        string url = (serverUrl ?? "").Trim().TrimEnd('/');
        lock (_gate)
        {
            if (_running is { IsCompleted: false } && string.Equals(_runningUrl, url, StringComparison.OrdinalIgnoreCase)) return _running;
            if (_running is { IsCompleted: false } running)
            {
                // Başka adres için süren iş bitince yenisi başlar (aynı anda iki istek yok).
                _running = running.ContinueWith(_ => RunAsync(url, reason, timeout ?? DefaultTimeout, ct), CancellationToken.None,
                    TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            }
            else _running = Task.Run(() => RunAsync(url, reason, timeout ?? DefaultTimeout, ct), CancellationToken.None);
            _runningUrl = url;
            return _running;
        }
    }

    private async Task<CentralSyncResult> RunAsync(string url, string reason, TimeSpan timeout, CancellationToken ct)
    {
        if (!CentralServer.TryParse(url, out var address, out string? parseProblem) || address is null)
        {
            var r = new CentralSyncResult(CentralSyncStatus.NotConfigured, parseProblem ?? "Merkezi sunucu adresi tanımlı değil — yalnızca yerel envanter.", false);
            Publish(BuildState(url, r.Status, r.Message, null));
            return r;
        }
        string normalized = CentralServer.Normalize(address);
        string? key;
        string? keyProblem;
        try
        {
            key = CentralCredentials.InventoryKey(Secrets, normalized, out keyProblem);   // Revizyon 87: yönetim kimliği, yoksa eski anahtar
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            key = null;
            keyProblem = "Anahtar dosyası okunamadı: " + ex.Message;
        }
        if (key is null)
        {
            var r = new CentralSyncResult(CentralSyncStatus.NotConfigured, keyProblem ?? "Bu bilgisayar merkezi sunucuyla eşleştirilmedi (Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir) — merkezi envanter alınmıyor.", false);
            Publish(BuildState(normalized, r.Status, r.Message, null));
            return r;
        }
        DateTime attempt = DateTime.UtcNow;
        Publish(BuildState(normalized, CentralSyncStatus.Running, "Senkronize ediliyor…", attempt));
        var result = await FetchAsync(address, normalized, key, timeout, ct).ConfigureAwait(false);
        // Anahtar metni günlüğe / duruma yazılmaz.
        string line = $"Merkezi envanter senkronizasyonu ({reason}, {address.Authority}): {result.Status} — {result.Message}";
        if (result.Status == CentralSyncStatus.Ok) log?.Info(line); else log?.Warn(line);
        Publish(BuildState(normalized, result.Status, result.Message, attempt));
        if (result.Changed) InventoryChanged?.Invoke();
        return result;
    }

    private async Task<CentralSyncResult> FetchAsync(Uri address, string normalized, string key, TimeSpan timeout, CancellationToken ct)
    {
        string path = CacheFile(normalized);
        var old = CentralInventoryCache.Load(path, normalized, out _);
        using var client = handlerFactory is null ? new HttpClient() : new HttpClient(handlerFactory(), disposeHandler: true);
        client.Timeout = timeout;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address, SnapshotPath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (old?.ETag is { Length: > 0 } etag && EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfNoneMatch.Add(tag);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.NotModified && old is not null)
            {
                old.LastSuccessUtc = DateTime.UtcNow;
                old.Save(path, DateTime.UtcNow);
                return new(CentralSyncStatus.Ok, $"Değişiklik yok (HTTP 304): {old.Computers.Count} bilgisayar, {old.Readers.Count} reader.", false);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new(CentralSyncStatus.Unauthorized, $"Merkezi sunucu kimliği geçersiz, iptal edilmiş ya da yetkisiz (HTTP {code}). Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir ile yeniden eşleştirin. Son sağlam önbellek korunuyor.", false);
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new(CentralSyncStatus.InvalidResponse, "Sunucu envanter API'sini sunmuyor (HTTP 404) — sunucu sürümünü / adresi denetleyin. Son sağlam önbellek korunuyor.", false);
            }
            if (!response.IsSuccessStatusCode)
            {
                return new(CentralSyncStatus.Unreachable, $"Sunucu envanteri veremedi (HTTP {code}). Son sağlam önbellek korunuyor.", false);
            }
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var fresh = Parse(body, normalized, response.Headers.ETag?.ToString());
            var problems = CentralInventoryCache.Validate(fresh);
            if (problems.Count > 0)
            {
                return new(CentralSyncStatus.InvalidResponse, "Sunucunun envanter yanıtı doğrulanamadı: " + string.Join("; ", problems.Take(3)) + ". Son sağlam önbellek korunuyor.", false);
            }
            fresh.FetchedUtc = fresh.LastSuccessUtc = DateTime.UtcNow;
            bool changed = old is null || old.ContentSha256 != fresh.ContentSha256 || old.Revision != fresh.Revision;
            fresh.Save(path, DateTime.UtcNow);
            return new(CentralSyncStatus.Ok, $"Envanter alındı: {fresh.Computers.Count} bilgisayar, {fresh.Readers.Count} reader (revizyon {fresh.Revision}).", changed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(CentralSyncStatus.Unreachable, $"Sunucu {timeout.TotalSeconds:0} sn içinde yanıt vermedi ({address.Authority}). Son sağlam önbellek korunuyor.", false);
        }
        catch (OperationCanceledException)
        {
            return new(CentralSyncStatus.Unreachable, "Senkronizasyon iptal edildi. Son sağlam önbellek korunuyor.", false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return new(CentralSyncStatus.Unreachable, $"Sunucuya ulaşılamadı ya da bağlantı yarıda kesildi ({address.Authority}): {ex.Message}. Son sağlam önbellek korunuyor.", false);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
        {
            return new(CentralSyncStatus.InvalidResponse, "Sunucunun yanıtı YBT envanteri değil: " + ex.Message + ". Son sağlam önbellek korunuyor.", false);
        }
    }

    /// <summary>Sunucunun anlık görüntü JSON'unu (camelCase) önbellek modeline çevirir. Beklenmeyen biçim → <see cref="JsonException"/>.</summary>
    public static CentralInventoryCache Parse(string json, string serverUrl, string? etag)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("computers", out var pcs) || pcs.ValueKind != JsonValueKind.Array
            || !root.TryGetProperty("readers", out var rds) || rds.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("computers / readers dizisi yok");
        }
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : throw new JsonException(name + " alanı yok");
        var cache = new CentralInventoryCache
        {
            ServerUrl = serverUrl,
            Revision = root.TryGetProperty("revision", out var rev) && rev.ValueKind == JsonValueKind.Number ? rev.GetInt64() : 0,
            ContentSha256 = Str(root, "contentSha256"),
            ETag = etag,
        };
        foreach (var c in pcs.EnumerateArray())
        {
            cache.Computers.Add(new CentralComputer(Str(c, "deviceUid"), Str(c, "name"), Str(c, "address"), Bool(c, "enabled"), Str(c, "description")));
        }
        foreach (var r in rds.EnumerateArray())
        {
            int? port = r.TryGetProperty("tcpPort", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;
            // Revizyon 98: kontrol (saat) portu ayrı alan; eski sunucu göndermez → boş (varsayılan 9999).
            int? control = r.TryGetProperty("controlPort", out var cp) && cp.ValueKind == JsonValueKind.Number ? cp.GetInt32() : null;
            string pc = Str(r, "computerUid");
            cache.Readers.Add(new CentralReader(Str(r, "deviceUid"), Str(r, "name"), Str(r, "ip"), port, pc.Length > 0 ? pc : null,
                Str(r, "connectionMethod"), Bool(r, "enabled"), Str(r, "description"), control));
        }
        return cache;
    }

    private CentralSyncState BuildState(string serverUrl, CentralSyncStatus status, string? message, DateTime? attempt)
    {
        string url = (serverUrl ?? "").Trim().TrimEnd('/');
        bool hasKey = false;
        if (url.Length > 0)
        {
            try { hasKey = CentralCredentials.HasInventory(Secrets, url); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log?.Warn("Merkezi anahtar dosyası okunamadı: " + ex.Message); }
        }
        string? problem = null;
        var cache = url.Length > 0 ? LoadCache(url, out problem) : null;
        string cacheState = cache is not null ? $"sağlam — {cache.FetchedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss} tarihli içerik, revizyon {cache.Revision}"
            : problem ?? "yok (henüz başarılı senkronizasyon olmadı)";
        if (url.Length == 0) message ??= "Merkezi sunucu tanımlı değil — yalnızca yerel envanter.";
        else if (!hasKey && status == CentralSyncStatus.NotConfigured) message ??= "Bu bilgisayar merkezi sunucuyla eşleştirilmedi (Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir) — merkezi envanter alınmıyor.";
        bool sameServer = string.Equals(State.ServerUrl, url, StringComparison.OrdinalIgnoreCase);
        var previous = !sameServer ? CentralSyncStatus.NotConfigured : State.Status == CentralSyncStatus.Running ? State.PreviousStatus : State.Status;
        return new CentralSyncState(status, message ?? State.Message, url, attempt ?? (sameServer ? State.LastAttemptUtc : null),
            cache?.LastSuccessUtc, cache?.Computers.Count ?? 0, cache?.Readers.Count ?? 0, cache is not null, cacheState, hasKey)
        {
            Revision = cache?.Revision, ContentSha256 = cache?.ContentSha256 ?? "", PreviousStatus = previous,
        };
    }

    private void Publish(CentralSyncState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }
}
