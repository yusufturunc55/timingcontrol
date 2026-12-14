using System.Text.Json;

namespace Timing.Storage;

/// <summary>
/// GENEL (bilgisayara ait) ayarlar. Yarışa özel ayarlar yarış dosyasında, reader'a özel ayarlar
/// yarış dosyasındaki reader kaydında tutulur; burada yer almaz.
/// Bu dosyada parola ya da API anahtarı saklanmaz.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultHost = "172.29.7.7";
    public const int DefaultPort = 10000;

    // ---- Genel ----
    /// <summary>Ana veri klasörü (yarış dosyaları, yedekler, dışa aktarım). Boş = varsayılan konum.</summary>
    public string? BaseFolder { get; set; }
    /// <summary>Arayüz dili: "tr" ya da "en".</summary>
    public string Language { get; set; } = "tr";
    /// <summary>Canlı geçiş listesinde gösterilecek kayıt sayısı.</summary>
    public int LiveViewItems { get; set; } = 25;
    /// <summary>Yeni yarışlar için varsayılan tag cooldown (saniye). Ham okumaları etkilemez.</summary>
    public int TagCooldownSeconds { get; set; } = 60;
    /// <summary>Revizyon 36: yeni yarışlar için genel Start Geçiş Penceresi (saniye; varsayılan 15:00). Açık yarışın değeri YBT.db'dedir.</summary>
    public int StartWindowSeconds { get; set; } = 900;
    /// <summary>Satır çözümleme iş parçacığı sayısı.</summary>
    public int TagThreads { get; set; } = 3;
    public bool ReadOnly { get; set; }
    public bool LoadStrict { get; set; }
    public bool AutoClearLiveView { get; set; }
    public int AutoClearSeconds { get; set; } = 60;
    public bool DisplayGender { get; set; } = true;
    public string? CompanyLogoPath { get; set; }

    // ---- Zaman biçimi (yalnızca gösterim) ----
    public bool Use24Hour { get; set; } = true;
    public string DateFormat { get; set; } = "dd.MM.yyyy";
    public int ClockDecimals { get; set; } = 2;
    public int GunDecimals { get; set; } = 2;
    public int ChipDecimals { get; set; } = 2;
    public int LapDecimals { get; set; } = 2;
    /// <summary>Bilgisayar alış zamanlarının gösterileceği saat dilimi. Boş = Windows saat dilimi.</summary>
    public string TimeZoneId { get; set; } = "";

    // ---- Görüntü ----
    /// <summary>"dark" ya da "light".</summary>
    public string Theme { get; set; } = "dark";
    public int UiScalePercent { get; set; } = 100;
    public int RowHeight { get; set; } = 24;
    public List<string> HiddenColumns { get; set; } = [];
    /// <summary>Kullanıcının tablo tercihleri: sütun genişlikleri, sırası ve sıralama ölçütü.</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];
    public List<string> ColumnOrder { get; set; } = [];
    public string? SortKey { get; set; }
    public bool SortDescending { get; set; }
    /// <summary>
    /// Revizyon 24: sonuç ekranındaki "Sırala" açılır kutusunun yarış başına son seçimi (anahtar: yarış veritabanının tam yolu,
    /// değer: iç ad, ör. "OnGunResult"). Yalnızca görünüm tercihidir; yarış dosyasına yazılmaz. Kayıt yoksa sütun sıralaması geçerlidir.
    /// </summary>
    public Dictionary<string, string> ResultSortByEvent { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Revizyon 24: yarışın kayıtlı sıralama seçimi (iç ad); yoksa null.</summary>
    public string? GetResultSort(string? eventPath) =>
        EventKey(eventPath) is { } key && ResultSortByEvent.TryGetValue(key, out var mode) ? mode : null;

    /// <summary>Revizyon 24: yarışın sıralama seçimini kaydeder; null = kaydı kaldır (sütun başlığı sıralaması kullanılır).</summary>
    public void SetResultSort(string? eventPath, string? mode)
    {
        if (EventKey(eventPath) is not { } key) return;
        if (string.IsNullOrWhiteSpace(mode)) ResultSortByEvent.Remove(key);
        else ResultSortByEvent[key] = mode;
    }

    private static string? EventKey(string? eventPath)
    {
        if (string.IsNullOrWhiteSpace(eventPath)) return null;
        try
        {
            return Path.GetFullPath(eventPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return eventPath.Trim();
        }
    }
    /// <summary>Kayıtlı sütun düzeninin sürümü. 2 = Revizyon 09 (Chip Time → Mat Time; Gun, Mat, ara geçişler yan yana).</summary>
    public int ColumnLayoutVersion { get; set; }
    /// <summary>Sol dikey navigasyon geniş (ikon + yazı) mı, dar (yalnız ikon) mı.</summary>
    public bool NavExpanded { get; set; } = true;
    public int LeftPanelWidth { get; set; } = 262;
    public int RightPanelWidth { get; set; } = 400;
    public bool RightPanelVisible { get; set; } = true;
    /// <summary>"standard" (yeşil/kırmızı) ya da "colorblind" (mavi/turuncu).</summary>
    public string StatusColors { get; set; } = "standard";
    public bool FullScreen { get; set; }
    public bool RememberWindow { get; set; } = true;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    // ---- Reader varsayılanları (yeni reader eklerken önerilir) ----
    public string Host { get; set; } = DefaultHost;
    public int Port { get; set; } = DefaultPort;
    public bool AutoReconnect { get; set; } = true;
    public int ConnectTimeoutSeconds { get; set; } = 5;

    // ---- Revizyon 54: reader saat doğrulaması ----
    /// <summary>Kabul edilebilir reader saat farkı (ms; ölçüm belirsizliği dahil). Varsayılan 500 ms.</summary>
    public int ClockToleranceMs { get; set; } = 500;
    /// <summary>Referans zaman (NTP) sunucuları, sırayla denenir. Boş = referans saat ölçülmez (hiçbir reader yeşil olmaz).</summary>
    public string ReferenceTimeServers { get; set; } = "time.ume.tubitak.gov.tr, tr.pool.ntp.org";

    // ---- Lisans / kurulum ----
    public string CompanyName { get; set; } = "";
    public string InstallationId { get; set; } = "";

    // ---- Merkezi sunucu (Revizyon 59) ----
    /// <summary>
    /// YBT merkezi sunucu (YBT.Server / Web Admin) adresi, ör. yerel Docker geliştirme ortamında Nginx adresi. SABİT KODLANMAZ; boş = sunucu
    /// kullanılmaz. Bu sürümde yalnızca salt okunur bağlantı denetiminde kullanılır; yarış zamanlaması sunucudan bağımsızdır. Parola / anahtar içermez.
    /// </summary>
    public string CentralServerUrl { get; set; } = "";

    /// <summary>
    /// Revizyon 91: herkese açık web sonuç adresinin ana bölümü (ör. <c>https://sonuc.example</c>); bağlantı = bu adres + "/" + sayısal yarış ID.
    /// Boş = merkezi sunucu adresi kullanılır. SABİT KODLANMAZ; erişilebilirliği Web Servisleri ekranında ayrıca denetlenir.
    /// </summary>
    public string CentralWebBaseUrl { get; set; } = "";

    /// <summary>
    /// Revizyon 60: merkezi envanter (bilgisayar / reader) otomatik senkronizasyonu. Yalnızca sunucu adresi VE envanter API anahtarı kayıtlıysa çalışır.
    /// Anahtar bu dosyada TUTULMAZ (Windows DPAPI ile şifreli, <see cref="CentralSecretStore"/>).
    /// </summary>
    public bool CentralAutoSync { get; set; } = true;

    /// <summary>Revizyon 60: otomatik envanter senkronizasyonu aralığı (sn; 15–3600, varsayılan 60).</summary>
    public int CentralSyncIntervalSeconds { get; set; } = 60;

    // ---- Mesaj şablonları ----
    public string TemplateFinish { get; set; } = DefaultTemplateFinish;
    public string TemplateSplit { get; set; } = DefaultTemplateSplit;
    public string TemplateResult { get; set; } = DefaultTemplateResult;
    public const string DefaultTemplateFinish = "Tebrikler {ad}! {yaris} {mesafe} yarışını {sure} ile tamamladınız.";
    public const string DefaultTemplateSplit = "{ad} {soyad} (#{gogus}) {nokta} noktasından {sure} ile geçti.";
    public const string DefaultTemplateResult = "{yaris} {mesafe} sonucunuz: {sure} (chip {chip_sure}). Genel {sira}., kategori {kategori_sira}.";

    // ---- Veritabanı ve yedekleme ----
    public bool AutoBackup { get; set; }
    public int BackupIntervalMinutes { get; set; } = 10;
    /// <summary>Boş = ana veri klasörü altındaki "yedekler".</summary>
    public string? BackupFolder { get; set; }
    public int BackupKeep { get; set; } = 5;

    public string? LastEventPath { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Revizyon 49: dosya okunamadıysa ya da bozuksa nedeni (açılışta hata kaydına yazılır); bozuk dosyanın kopyası <see cref="CorruptCopyPath"/>.
    /// Ayar dosyasına yazılmaz.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? LoadProblem { get; private set; }

    /// <summary>Revizyon 49: bozuk ayar dosyasının saklanan kopyası (varsayılan ayarlar kaydedilince özgün içerik kaybolmasın).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? CorruptCopyPath { get; private set; }

    /// <summary>
    /// Dosya yoksa ya da bozuksa varsayılan ayarları döner. Kurulum kimliği yoksa üretir. Revizyon 49: bozuk dosya artık sessizce ezilmez —
    /// önce yanına zaman damgalı kopyası alınır ve neden <see cref="LoadProblem"/> ile bildirilir.
    /// </summary>
    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        string? problem = null, copy = null;
        try
        {
            if (File.Exists(path)) settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            problem = "Ayar dosyası bozuk, varsayılan ayarlar kullanıldı: " + ex.Message;
            copy = KeepCorruptCopy(path, ref problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = "Ayar dosyası okunamadı, varsayılan ayarlar kullanıldı: " + ex.Message;
        }
        settings ??= new AppSettings();
        settings.LoadProblem = problem;
        settings.CorruptCopyPath = copy;
        if (settings.InstallationId.Length == 0) settings.InstallationId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        settings.Normalize();
        return settings;
    }

    private static string? KeepCorruptCopy(string path, ref string problem)
    {
        try
        {
            // Aynı bozuk içerik daha önce saklandıysa (ör. ayarlar açılışta iki kez okunur) yeni kopya alınmaz.
            byte[] content = File.ReadAllBytes(path);
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (dir is not null && Directory.EnumerateFiles(dir, Path.GetFileName(path) + ".bozuk-*").FirstOrDefault(f => File.ReadAllBytes(f).AsSpan().SequenceEqual(content)) is { } same)
            {
                problem += " (bozuk dosyanın kopyası: " + same + ")";
                return same;
            }
            string copy = path + ".bozuk-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            for (int i = 2; File.Exists(copy); i++) copy = path + ".bozuk-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + i;
            File.Copy(path, copy);
            problem += " (bozuk dosyanın kopyası: " + copy + ")";
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem += " (bozuk dosyanın kopyası alınamadı: " + ex.Message + ")";
            return null;
        }
    }

    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // Önce geçici dosyaya yaz, sonra değiştir: yazma yarıda kesilirse eski ayarlar bozulmaz.
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;

    /// <summary>Elle düzenlenmiş ya da eski dosyadan gelen sınır dışı değerleri güvenli aralığa çeker.</summary>
    public void Normalize()
    {
        Language = Language == "en" ? "en" : "tr";
        LiveViewItems = Math.Clamp(LiveViewItems, 5, 500);
        TagCooldownSeconds = Math.Clamp(TagCooldownSeconds, 1, 3600);
        StartWindowSeconds = Math.Clamp(StartWindowSeconds, 1, 6 * 3600);
        TagThreads = Math.Clamp(TagThreads, 1, 16);
        AutoClearSeconds = Math.Clamp(AutoClearSeconds, 5, 3600);
        ClockDecimals = Math.Clamp(ClockDecimals, 0, 2);
        GunDecimals = Math.Clamp(GunDecimals, 0, 2);
        ChipDecimals = Math.Clamp(ChipDecimals, 0, 2);
        LapDecimals = Math.Clamp(LapDecimals, 0, 2);
        if (DateFormat is not ("dd.MM.yyyy" or "yyyy-MM-dd" or "dd/MM/yyyy" or "MM/dd/yyyy")) DateFormat = "dd.MM.yyyy";
        Theme = Theme == "light" ? "light" : "dark";
        StatusColors = StatusColors == "colorblind" ? "colorblind" : "standard";
        UiScalePercent = Math.Clamp(UiScalePercent, 80, 150);
        RowHeight = Math.Clamp(RowHeight, 18, 40);
        LeftPanelWidth = Math.Clamp(LeftPanelWidth, 170, 600);
        RightPanelWidth = Math.Clamp(RightPanelWidth, 220, 800);
        Port = Math.Clamp(Port, 1, 65535);
        ConnectTimeoutSeconds = Math.Clamp(ConnectTimeoutSeconds, 1, 60);
        ClockToleranceMs = Math.Clamp(ClockToleranceMs, 10, 60000);
        ReferenceTimeServers ??= "";
        CentralServerUrl ??= "";
        CentralWebBaseUrl ??= "";
        CentralSyncIntervalSeconds = Math.Clamp(CentralSyncIntervalSeconds, 15, 3600);
        BackupIntervalMinutes = Math.Clamp(BackupIntervalMinutes, 1, 1440);
        BackupKeep = Math.Clamp(BackupKeep, 1, 100);
        HiddenColumns ??= [];
        ColumnWidths ??= [];
        ColumnOrder ??= [];
        // JSON'dan gelen sözlük büyük/küçük harf duyarlıdır; yol karşılaştırması için duyarsız hale getirilir.
        var sorts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in ResultSortByEvent ?? []) if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v)) sorts[k] = v;
        ResultSortByEvent = sorts;
        MigrateColumnLayout();
    }

    /// <summary>
    /// Revizyon 09: eski "ChipTime" sütun anahtarını "MatTime"a taşır ve kayıtlı sıralamada Mat Time ile ara geçiş
    /// sütunlarını Gun Time'ın hemen arkasına alır. Diğer sütunların kullanıcı sırası, genişlikleri ve gizlilikleri korunur.
    /// Yalnızca bir kez çalışır.
    /// </summary>
    private void MigrateColumnLayout()
    {
        if (ColumnLayoutVersion >= 2) return;
        const string oldKey = "ChipTime", newKey = "MatTime";
        HiddenColumns = [.. HiddenColumns.Select(k => k == oldKey ? newKey : k).Distinct()];
        if (ColumnWidths.Remove(oldKey, out double w)) ColumnWidths.TryAdd(newKey, w);
        if (SortKey == oldKey) SortKey = newKey;
        var order = ColumnOrder.Select(k => k == oldKey ? newKey : k).Distinct().ToList();
        if (order.Count > 0)
        {
            var block = new List<string> { newKey };
            block.AddRange(order.Where(k => k.StartsWith("Split", StringComparison.Ordinal)));
            order.RemoveAll(block.Contains);
            int gun = order.IndexOf("Gun");
            order.InsertRange(gun >= 0 ? gun + 1 : order.Count, block);
        }
        ColumnOrder = order;
        ColumnLayoutVersion = 2;
    }
}

/// <summary>Mesaj şablonlarındaki {alan} yer tutucularını doldurur. Bilinmeyen alanlar olduğu gibi bırakılır.</summary>
public static class MessageTemplate
{
    public static readonly string[] Fields = ["ad", "soyad", "gogus", "yaris", "mesafe", "nokta", "sure", "chip_sure", "sira", "kategori_sira"];

    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        string result = template;
        foreach (var (key, value) in values) result = result.Replace("{" + key + "}", value, StringComparison.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>Şablonda tanınmayan {alan} adlarını döner.</summary>
    public static List<string> UnknownFields(string template)
    {
        var unknown = new List<string>();
        int i = 0;
        while ((i = template.IndexOf('{', i)) >= 0)
        {
            int end = template.IndexOf('}', i);
            if (end < 0) break;
            string name = template[(i + 1)..end];
            if (!Fields.Contains(name, StringComparer.OrdinalIgnoreCase)) unknown.Add(name);
            i = end + 1;
        }
        return unknown;
    }
}
