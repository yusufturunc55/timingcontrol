using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 77: bir tamamlama kaynağının sonucu (kaynak adı dosya adıdır; içerik / kişisel veri yok).</summary>
public sealed record ContactSourceReport(string Source, ContactBackfillResult? Result, string? Problem);

/// <summary>
/// Revizyon 77: mevcut yarışlarda StartList'teki e-posta / telefon bilgisinin tamamlanması.
/// Kök neden: eski program yarışı dönüştürülürken sporcu dosyasının (Contestants.txt) Email / Phone alanları okunmuyordu; Revizyon 74'ten
/// önce yüklenen StartList'lerde de bu alanlar yoktu. Yarış YENİDEN OLUŞTURULMADAN ve StartList YENİDEN YÜKLENMEDEN, yarış klasöründeki
/// kaynaklardan (Import klasörüne kopyalanmış StartList'ler ve eski programın özgün sporcu dosyası) açılışta BİR KEZ tamamlanır (önce yedek).
/// </summary>
public sealed partial class EventRuntime
{
    public const string ContactsR77Key = "contacts_r77";

    /// <summary>Son tamamlamanın kaynak raporları (tanılama / test; kişisel veri yok).</summary>
    public IReadOnlyList<ContactSourceReport> LastContactBackfill { get; private set; } = [];

    /// <summary>
    /// Açılışta bir kez: yarış klasöründeki kaynaklardan eksik e-posta / telefon tamamlanır. Kaynak sırası: Import klasöründeki StartList'ler
    /// (yeniden eskiye), sonra eski programın özgün sporcu dosyası. Önceki kaynağın doldurduğu alan sonrakiyle değişmez.
    /// </summary>
    public IReadOnlyList<ContactSourceReport> BackfillContactsIfNeeded()
    {
        if (ReadOnly || Db.GetSetting(ContactsR77Key) == "1") return [];
        var reports = new List<ContactSourceReport>();
        foreach (var (label, load) in ContactSources())
        {
            List<ContactSourceRow> rows;
            try
            {
                rows = load();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Xml.XmlException)
            {
                // Okunamayan kaynak atlanır ve raporlanır; diğer kaynaklar işlenir.
                reports.Add(new ContactSourceReport(label, null, ex.Message));
                _log.Warn($"E-posta / telefon tamamlama: kaynak okunamadı: {label}", ex.Message);
                continue;
            }
            if (rows.Count == 0) continue;
            reports.Add(new ContactSourceReport(label, ApplyContactBackfill(rows, label), null));
        }
        Db.SetSetting(ContactsR77Key, "1");
        LastContactBackfill = reports;
        return reports;
    }

    /// <summary>
    /// Kaynak satırlarını uygular: yalnızca boş alanlar, göğüs no + ad doğrulamasıyla. Değişiklik varsa önce güvenlik yedeği alınır.
    /// Derece, chip, kategori, mesafe, grup ve sıralama değişmez (motorda yalnızca iletişim alanları güncellenir).
    /// </summary>
    public ContactBackfillResult ApplyContactBackfill(IReadOnlyList<ContactSourceRow> rows, string sourceLabel)
    {
        EnsureWritable();
        var athletes = Engine.Athletes;
        var plan = ContactBackfill.Plan(athletes, rows);
        if (plan.Changes.Count > 0)
        {
            string backup = SafetyBackup(Path.Combine(RaceFolderPath is { } f && Directory.Exists(f) ? f : Path.GetDirectoryName(Db.Path) ?? ".", RaceFolder.BackupDir));
            var byId = athletes.ToDictionary(a => a.Id);
            var save = plan.Changes.Where(c => byId.ContainsKey(c.AthleteId)).Select(c => byId[c.AthleteId] with { Email = c.Email, Phone = c.Phone }).ToList();
            lock (_applyGate)
            {
                Db.SaveAthletes(save);
                Engine.SetContacts(plan.Changes);
            }
            _log.Info($"E-posta / telefon tamamlandı ({sourceLabel}): {save.Count} sporcu. Yedek: {backup}. {plan.Summary()}");
            RecalculateNow();
            StructureChanged?.Invoke();
        }
        else
        {
            _log.Info($"E-posta / telefon tamamlama ({sourceLabel}): değişiklik yok. {plan.Summary()}");
        }
        return plan;
    }

    /// <summary>Yarış klasöründeki tamamlama kaynakları (yalnızca okunur; hiçbir dosya değiştirilmez).</summary>
    private List<(string Label, Func<List<ContactSourceRow>> Load)> ContactSources()
    {
        var list = new List<(string, Func<List<ContactSourceRow>>)>();
        if (RaceFolderPath is not { } folder || !Directory.Exists(folder)) return list;
        string import = Path.Combine(folder, RaceFolder.ImportDir);
        if (Directory.Exists(import))
        {
            foreach (var file in new DirectoryInfo(import).EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                         .Where(f => f.Extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(f => f.LastWriteTimeUtc))
            {
                string path = file.FullName;
                list.Add((RaceFolder.Relative(folder, path), () => ReadStartListContacts(path)));
            }
        }
        string legacy = Path.Combine(import, "Eski program", RaceFolder.ContestantsFile);
        if (File.Exists(legacy))
        {
            list.Add((RaceFolder.Relative(folder, legacy), () =>
                ContactBackfill.FromLegacy(LegacyFormats.ParseContestants(LegacyRaceFolder.ReadLines(legacy), []))));
        }
        return list;
    }

    /// <summary>
    /// StartList dosyasından e-posta / telefon satırları. Sütunlar başlıktan önerilir (<see cref="AthleteSheet.SuggestColumns"/>); göğüs no,
    /// ad ya da soyad ve en az bir iletişim sütunu kesin bulunamazsa dosya StartList sayılmaz (boş liste — tahmin yapılmaz).
    /// </summary>
    public static List<ContactSourceRow> ReadStartListContacts(string path)
    {
        var info = new FileInfo(path);
        if (info.Length == 0 || info.Length > TabularReader.MaxSizeBytes) return [];
        byte[] content;
        using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) // başka programda açık olabilir; yalnızca okunur
        {
            content = new byte[s.Length];
            s.ReadExactly(content);
        }
        var data = TabularReader.Read(content);
        var cols = AthleteSheet.SuggestColumns(data.FirstNonBlank?.Cells ?? []);
        bool contact = cols.ContainsKey(AthleteField.Email) || cols.ContainsKey(AthleteField.Phone);
        bool name = cols.ContainsKey(AthleteField.FirstName) || cols.ContainsKey(AthleteField.LastName);
        if (!cols.ContainsKey(AthleteField.Bib) || !name || !contact || cols.Values.GroupBy(v => v).Any(g => g.Count() > 1)) return [];
        return ContactBackfill.FromSheet(AthleteSheet.Parse(data, true, cols).Rows);
    }
}
