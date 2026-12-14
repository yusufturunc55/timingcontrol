using System.Globalization;
using System.Text;

namespace Timing.Racing;

/// <summary>Sporcu kayıt listesinde eşleştirilebilen alanlar.</summary>
public enum AthleteField
{
    Bib,
    FirstName,
    LastName,
    Gender,
    Birth,
    AgeCategory,
    Distance,
    RaceGroup,
    Country,
    Club,
    ChipId,
    // Revizyon 74: kişisel iletişim ve konum alanları (yalnızca sporcu yönetimi; sonuçlara yazılmaz).
    Email,
    Phone,
    City,
    Town,
    // Revizyon 91: StartList Türkçe alan standardı — "Sıra No" göğüs numarası DEĞİLDİR; "İkinci Ad" ad / soyaddan ayrı.
    SeqNo,
    MiddleName,
}

/// <summary>Excel sporcu listesinin bir satırı. Tüm alanlar dosyadaki metin olarak tutulur (baştaki sıfırlar korunur).</summary>
/// <param name="Email">Revizyon 74: e-posta; null = dosyada bu sütun eşleştirilmedi (mevcut kayıttaki değer korunur), "" = sütun var, hücre boş.</param>
/// <param name="Phone">Telefon METİN olarak (baştaki 0, +90 korunur); null = sütun yok.</param>
/// <param name="Extra">Eşleştirilmemiş ek sütunlar (<see cref="AthleteExtras"/> biçimi); null = başlık satırı yok (ek sütun bilinmiyor).</param>
public sealed record SheetAthlete(int LineNo, string Bib, string FirstName, string LastName, string Gender, string Birth,
    string AgeCategory, string Distance, string Country, string Club, string ChipId, string Group = "",
    string? Email = null, string? Phone = null, string? City = null, string? Town = null, string? Extra = null, string? SeqNo = null, string? MiddleName = null)
{
    public string FullName => (FirstName + " " + LastName).Trim();
}

public sealed record SheetIssue(int LineNo, string Bib, bool IsError, string Message)
{
    public string Severity => IsError ? "Hata" : "Uyarı";
}

public sealed class AthleteSheetResult
{
    public required IReadOnlyList<SheetAthlete> Rows { get; init; }
    public required IReadOnlyList<SheetIssue> Issues { get; init; }
    public int BlankRows { get; init; }
    public int ErrorRows => Issues.Where(i => i.IsError).Select(i => i.LineNo).Distinct().Count();
    public int WarningRows => Issues.Where(i => !i.IsError).Select(i => i.LineNo).Distinct().Count();
}

/// <summary>
/// Sporcu kayıt listesi (Excel/CSV) okuma: sütunlar kullanıcının eşleştirmesine göre alınır, eksik ve hatalı kayıtlar raporlanır.
/// Hiçbir değer uydurulmaz; göğüs numarası ve chip metin olarak korunur.
/// </summary>
public static class AthleteSheet
{
    public static readonly IReadOnlyDictionary<AthleteField, string> Labels = new Dictionary<AthleteField, string>
    {
        [AthleteField.Bib] = "Göğüs numarası (Bib)",
        [AthleteField.FirstName] = "Ad",
        [AthleteField.LastName] = "Soyad",
        [AthleteField.Gender] = "Cinsiyet",
        [AthleteField.Birth] = "Doğum tarihi / yılı",
        [AthleteField.AgeCategory] = "Kategori (yaş kategorisi)",
        [AthleteField.Distance] = "Parkur mesafesi (Course Distance)",
        [AthleteField.RaceGroup] = "Yarış grubu (Race Group)",
        [AthleteField.Country] = "Ülke",
        [AthleteField.Club] = "Kulüp",
        [AthleteField.ChipId] = "Chip ID (varsa)",
        [AthleteField.Email] = "E-posta",
        [AthleteField.Phone] = "Telefon",
        [AthleteField.City] = "Şehir",
        [AthleteField.Town] = "İlçe",
        [AthleteField.SeqNo] = "Sıra No",
        [AthleteField.MiddleName] = "İkinci Ad",
    };

    private static readonly Dictionary<AthleteField, string[]> Aliases = new()
    {
        [AthleteField.Bib] = ["bib", "bibno", "bibnumber", "gogus", "gogusno", "gogusnumarasi", "numara", "no", "startno", "yarisno"],
        [AthleteField.FirstName] = ["ad", "adi", "isim", "firstname", "first", "name", "givenname"],
        [AthleteField.LastName] = ["soyad", "soyadi", "soyisim", "lastname", "surname", "familyname"],
        [AthleteField.Gender] = ["cinsiyet", "cins", "gender", "sex"],
        [AthleteField.Birth] = ["dogumtarihi", "dogumyili", "dogum", "birthdate", "dateofbirth", "dob", "birthyear"],
        [AthleteField.AgeCategory] = ["kategori", "yaskategorisi", "yasgrubu", "agecategory", "category", "agegroup", "ageclass"],
        [AthleteField.Distance] = ["mesafe", "yarismesafesi", "parkur", "parkurmesafesi", "yaris", "distance", "coursedistance", "course", "race", "event"],
        [AthleteField.RaceGroup] = ["yarisgrubu", "grup", "grubu", "racegroup", "group"],
        [AthleteField.Country] = ["ulke", "uyruk", "country", "nationality", "nat"],
        [AthleteField.Club] = ["kulup", "takim", "club", "team", "kulupkurum", "kurum", "kurulus", "kulupkurulus"],
        [AthleteField.ChipId] = ["chip", "chipid", "chipno", "tag", "tagid", "rfid", "transponder"],
        [AthleteField.Email] = ["email", "eposta", "mail", "emailadresi", "epostaadresi", "mailadresi", "emailaddress"],
        [AthleteField.Phone] = ["phone", "mobile", "gsm", "telephone", "telefon", "ceptelefonu", "cep", "tel", "telefonno", "telefonnumarasi", "phonenumber", "mobilephone", "mobileno", "gsmno"],
        [AthleteField.City] = ["sehir", "il", "city"],
        [AthleteField.Town] = ["ilce", "town", "district"],
        [AthleteField.SeqNo] = ["sirano", "sira", "siranumarasi"],
        [AthleteField.MiddleName] = ["ikinciad", "ikinciadi", "middlename", "middle"],
    };

    /// <summary>
    /// Revizyon 74: bu alanlarda birden çok sütun aynı alana uyuyorsa (ör. "Telefon" ve "Cep Telefonu") öneri YAPILMAZ — hangisinin
    /// kullanılacağı tahmin edilmez, kullanıcı seçer. (Önceki alanların öneri davranışı değişmedi.)
    /// </summary>
    private static readonly HashSet<AthleteField> NoGuessWhenAmbiguous = [AthleteField.Email, AthleteField.Phone, AthleteField.City, AthleteField.Town];

    private static readonly HashSet<string> KnownGenders = ["E", "K", "M", "F", "ERKEK", "KADIN", "BAY", "BAYAN", "MALE", "FEMALE", "MAN", "WOMAN"];

    /// <summary>
    /// Başlık adlarından ÖNERİ üretir (yalnızca birebir bilinen adlar). Öneri ekranda gösterilir ve kullanıcı onaylar ya da değiştirir.
    /// </summary>
    public static Dictionary<AthleteField, int> SuggestColumns(IReadOnlyList<string> header)
    {
        var result = new Dictionary<AthleteField, int>();
        var ambiguous = new HashSet<AthleteField>();
        for (int i = 0; i < header.Count; i++)
        {
            string key = NormalizeHeader(header[i]);
            if (key.Length == 0) continue;
            foreach (var (field, names) in Aliases)
            {
                if (!names.Contains(key)) continue;
                if (!result.ContainsKey(field))
                {
                    result[field] = i;
                    break;
                }
                if (NoGuessWhenAmbiguous.Contains(field))
                {
                    ambiguous.Add(field);
                    break;
                }
            }
        }
        foreach (var f in ambiguous) result.Remove(f);
        return result;
    }

    public static string NormalizeHeader(string text)
    {
        string lower = text.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        var sb = new StringBuilder(lower.Length);
        foreach (char c in lower)
        {
            char m = c switch { 'ı' => 'i', 'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => c };
            if (char.IsAsciiLetterOrDigit(m)) sb.Append(m);
        }
        return sb.ToString();
    }

    public static AthleteSheetResult Parse(TabularData data, bool hasHeader, IReadOnlyDictionary<AthleteField, int> columns,
        IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (!columns.TryGetValue(AthleteField.Bib, out int bibCol) || bibCol < 0)
        {
            throw new ArgumentException("Göğüs numarası (Bib) sütunu seçilmeden içe aktarma yapılamaz.");
        }
        var rows = new List<SheetAthlete>();
        var issues = new List<SheetIssue>();
        int blank = 0, seen = 0, total = data.Rows.Count;
        // Revizyon 74: eşleştirilmemiş, başlığı olan sütunlar "Ek Bilgiler" olarak saklanır (anahtar = dosyadaki başlık). Başlık yoksa bilinmez.
        var mapped = columns.Values.Where(c => c >= 0).ToHashSet();
        var header = hasHeader ? data.FirstNonBlank : null;
        var extraCols = header is null ? [] : Enumerable.Range(0, data.ColumnCount)
            .Where(i => !mapped.Contains(i) && header.Cell(i).Length > 0).Select(i => (Index: i, Key: header.Cell(i))).ToList();
        string? Opt(TabularRow row, AthleteField f) => columns.TryGetValue(f, out int c) && c >= 0 ? row.Cell(c) : null;
        var percent = new PercentReporter(progress);
        foreach (var row in data.DataRows(hasHeader))
        {
            if ((++seen & 1023) == 0)
            {
                ct.ThrowIfCancellationRequested();
                percent.Report(seen, total + total / 10); // son %10: tekrarlanan göğüs no denetimi
            }
            if (row.IsBlank)
            {
                blank++;
                continue;
            }
            string Get(AthleteField f) => columns.TryGetValue(f, out int c) ? row.Cell(c) : "";
            bool Numeric(AthleteField f) => columns.TryGetValue(f, out int c) && row.IsNumeric(c);

            var a = new SheetAthlete(row.LineNo, Get(AthleteField.Bib), Get(AthleteField.FirstName), Get(AthleteField.LastName),
                Get(AthleteField.Gender), Get(AthleteField.Birth), Get(AthleteField.AgeCategory), Get(AthleteField.Distance),
                Get(AthleteField.Country), Get(AthleteField.Club), Get(AthleteField.ChipId), Get(AthleteField.RaceGroup),
                Opt(row, AthleteField.Email), Opt(row, AthleteField.Phone), Opt(row, AthleteField.City), Opt(row, AthleteField.Town),
                header is null ? null : AthleteExtras.Format(extraCols.Select(x => new KeyValuePair<string, string>(x.Key, row.Cell(x.Index)))),
                Opt(row, AthleteField.SeqNo), Opt(row, AthleteField.MiddleName));
            rows.Add(a);
            foreach (var (isError, message) in Check(a))
            {
                issues.Add(new SheetIssue(a.LineNo, a.Bib, isError, message));
            }
            if (Numeric(AthleteField.Phone))
            {
                issues.Add(new SheetIssue(a.LineNo, a.Bib, false, "telefon Excel'de SAYI olarak saklanmış; baştaki 0 dosyada zaten kaybolmuş olabilir (hücreyi Metin biçiminde kaydedin)"));
            }
            if (Numeric(AthleteField.Bib) || Numeric(AthleteField.ChipId))
            {
                issues.Add(new SheetIssue(a.LineNo, a.Bib, false, "göğüs no / chip Excel'de SAYI olarak saklanmış; baştaki sıfırlar dosyada zaten kaybolmuş olabilir (hücreyi Metin biçiminde kaydedin)"));
            }
        }

        ct.ThrowIfCancellationRequested();
        // Dosya içinde tekrarlanan göğüs numaraları (hiçbiri otomatik seçilmez).
        foreach (var g in rows.Where(r => r.Bib.Length > 0).GroupBy(r => r.Bib, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            string lines = string.Join(", ", g.Select(r => r.LineNo.ToString(CultureInfo.InvariantCulture)));
            foreach (var r in g) issues.Add(new SheetIssue(r.LineNo, r.Bib, true, $"göğüs no {r.Bib} dosyada birden fazla satırda (satır {lines})"));
        }
        issues.Sort((x, y) => x.LineNo != y.LineNo ? x.LineNo.CompareTo(y.LineNo) : y.IsError.CompareTo(x.IsError));
        percent.Report(1);
        return new AthleteSheetResult { Rows = rows, Issues = issues, BlankRows = blank };
    }

    /// <summary>Tek satırın denetimi. Hata = satır içe aktarılmaz; uyarı = aktarılır ama bildirilir.</summary>
    public static IEnumerable<(bool IsError, string Message)> Check(SheetAthlete a)
    {
        if (a.Bib.Length == 0) yield return (true, "göğüs numarası boş");
        if (a.ChipId.Length > 0 && !ChipIds.IsValid(a.ChipId)) yield return (true, $"geçersiz chip \"{a.ChipId}\" ({ChipIds.RuleText})");
        if (a.FirstName.Length == 0 && a.LastName.Length == 0) yield return (false, "ad ve soyad boş");
        else if (a.FirstName.Length == 0) yield return (false, "ad boş");
        else if (a.LastName.Length == 0) yield return (false, "soyad boş");
        if (a.Gender.Length > 0 && !KnownGenders.Contains(a.Gender.ToUpper(CultureInfo.GetCultureInfo("tr-TR")))) yield return (false, $"cinsiyet tanınmadı: \"{a.Gender}\"");
        if (a.Birth.Length > 0 && !IsValidBirth(a.Birth)) yield return (false, $"doğum tarihi/yılı geçersiz: \"{a.Birth}\"");
        if (a.Distance.Length == 0) yield return (false, "parkur mesafesi boş (mesafe kendiliğinden atanmaz)");
    }

    public static bool IsValidBirth(string text)
    {
        string s = text.Trim();
        int now = DateTime.Today.Year;
        if (s.Length == 4 && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int year)) return year >= 1900 && year <= now;
        string[] formats = ["d.M.yyyy", "dd.MM.yyyy", "d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "d.M.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm:ss"];
        return DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year >= 1900 && d <= DateTime.Today;
    }
}

/// <summary>Eşleştirme planındaki tek kayıt: mevcut kaydın güncellenmesi ya da yeni kayıt.</summary>
/// <param name="ExistingId">Güncellenecek mevcut sporcu kaydı (0 = yeni kayıt).</param>
/// <param name="ChipId">Eşleştirme sonrası chip (boş = chip bulunamadı).</param>
/// <param name="MergedChipOnlyId">Göğüs numarasız Tag List kaydı bu sporcuya birleştirildiyse o kaydın numarası (silinir; chip bu sporcuya geçer).</param>
public sealed record PlannedAthlete(SheetAthlete Source, int ExistingId, string ChipId, int MergedChipOnlyId);

public sealed record MatchIssue(SheetAthlete Row, string Message);

/// <summary>Eşleştirme sonucu. Kullanıcı onaylamadan hiçbir şey kaydedilmez.</summary>
public sealed class MatchPlan
{
    public required IReadOnlyList<PlannedAthlete> Planned { get; init; }
    /// <summary>Hiçbir sporcuya bağlanmayan Tag List kayıtları (chip var, sporcu bilgisi yok).</summary>
    public required IReadOnlyList<Athlete> ChipsWithoutAthlete { get; init; }
    public required IReadOnlyList<MatchIssue> DuplicateBibs { get; init; }
    public required IReadOnlyList<MatchIssue> ChipConflicts { get; init; }
    public required IReadOnlyList<MatchIssue> Invalid { get; init; }
    public int TotalAthletes { get; init; }
    public int UniqueChips { get; init; }
    /// <summary>
    /// Revizyon 05: yarışta Tag List onaylı → yalnızca koşu listesindeki göğüs numaraları güncellenir; listede olmayan
    /// sporcular EKLENMEZ, <see cref="NotInTagList"/> raporunda gösterilir.
    /// </summary>
    public bool RestrictedToTagList { get; init; }
    /// <summary>Tag List'te (koşu listesinde) bulunamayan göğüs numaraları; listeye eklenmez.</summary>
    public IReadOnlyList<MatchIssue> NotInTagList { get; init; } = [];
    /// <summary>Koşu listesindeki göğüs numarası sayısı (Tag List kaydı).</summary>
    public int RunListCount { get; init; }
    /// <summary>Bu içe aktarmadan sonra da "Kayıtsız" kalacak göğüs numaraları.</summary>
    public IReadOnlyList<Athlete> UnregisteredRemaining { get; init; } = [];

    public IEnumerable<PlannedAthlete> Matched => Planned.Where(p => p.ChipId.Length > 0);
    public IEnumerable<PlannedAthlete> WithoutChip => Planned.Where(p => p.ChipId.Length == 0);
    public int MatchedCount => Planned.Count(p => p.ChipId.Length > 0);
    /// <summary>Koşu listesindeki mevcut bir göğüs numarasıyla eşleşen sporcu (satır güncellenir, yeni satır açılmaz).</summary>
    public int MatchedToRunList => Planned.Count(p => p.ExistingId != 0);
    public int NotAppliedCount => DuplicateBibs.Count + ChipConflicts.Count + Invalid.Count + NotInTagList.Count;

    public string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"sporcu={TotalAthletes}; koşu_listesi={RunListCount}; koşu_listesiyle_eşleşen={MatchedToRunList}; tag_listte_yok={NotInTagList.Count}; kayıtsız_kalan={UnregisteredRemaining.Count}; " +
        $"benzersiz_chip={UniqueChips}; chip_ile_eşleşen={MatchedCount}; chipsiz_sporcu={WithoutChip.Count()}; sporcusuz_chip={ChipsWithoutAthlete.Count}; tekrarlanan_bib={DuplicateBibs.Count}; çakışan_chip={ChipConflicts.Count}; geçersiz={Invalid.Count}; sadece_tag_list={RestrictedToTagList}");
}

/// <summary>
/// Sporcu listesini yarışın mevcut kayıtlarıyla (Tag List'ten gelen chip + göğüs no) GÖĞÜS NUMARASI üzerinden eşleştirir.
///  • Satır sırasına göre eşleştirme yapılmaz.
///  • Tag List'te göğüs numarası olmayan chipler tahminle atanmaz; ancak listede açıkça yazan chip ID ya da elle/ek listeyle atanır.
///  • Tekrarlanan göğüs numarası, çakışan chip ve geçersiz satırlar UYGULANMAZ; kullanıcı düzeltip yeniden kontrol eder.
/// </summary>
public static class AthleteMatcher
{
    /// <param name="restrictToExisting">
    /// true (yarışta Tag List onaylı): yalnızca koşu listesinde bulunan göğüs numaraları güncellenir; bulunmayanlar
    /// eklenmez, <see cref="MatchPlan.NotInTagList"/> olarak raporlanır. false: eski davranış (bulunmayan yeni kayıt olur).
    /// </param>
    public static MatchPlan Plan(IReadOnlyList<Athlete> existing, IReadOnlyList<SheetAthlete> rows, bool restrictToExisting = false)
    {
        var byBib = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        var byChip = new Dictionary<string, Athlete>(StringComparer.Ordinal);
        foreach (var a in existing)
        {
            if (a.Bib.Length > 0) byBib.TryAdd(a.Bib, a);
            if (a.ChipId.Length > 0) byChip.TryAdd(ChipIds.Key(a.ChipId), a);
        }

        var invalid = new List<MatchIssue>();
        var valid = new List<SheetAthlete>();
        foreach (var r in rows)
        {
            var errors = AthleteSheet.Check(r).Where(c => c.IsError).Select(c => c.Message).ToList();
            if (errors.Count > 0) invalid.Add(new MatchIssue(r, string.Join("; ", errors)));
            else valid.Add(r);
        }

        var duplicates = new List<MatchIssue>();
        var dupBibs = valid.GroupBy(r => r.Bib, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
        foreach (var g in dupBibs)
        {
            string lines = string.Join(", ", g.Select(r => r.LineNo.ToString(CultureInfo.InvariantCulture)));
            duplicates.AddRange(g.Select(r => new MatchIssue(r, $"göğüs no {r.Bib} listede birden fazla (satır {lines})")));
        }
        var dupSet = dupBibs.SelectMany(g => g).ToHashSet();
        var candidates = valid.Where(r => !dupSet.Contains(r)).ToList();

        var conflicts = new List<MatchIssue>();
        var dupChips = candidates.Where(r => r.ChipId.Length > 0).GroupBy(r => ChipIds.Key(r.ChipId)).Where(g => g.Count() > 1).ToList();
        foreach (var g in dupChips)
        {
            string bibs = string.Join(", ", g.Select(r => r.Bib));
            conflicts.AddRange(g.Select(r => new MatchIssue(r, $"chip {r.ChipId} listede birden fazla sporcuya atanmış (göğüs no {bibs})")));
        }
        var chipDupSet = dupChips.SelectMany(g => g).ToHashSet();

        var planned = new List<PlannedAthlete>();
        var touched = new HashSet<int>();
        var notInList = new List<MatchIssue>();
        foreach (var r in candidates)
        {
            if (chipDupSet.Contains(r)) continue;
            byBib.TryGetValue(r.Bib, out var target);
            if (restrictToExisting && target is null)
            {
                notInList.Add(new MatchIssue(r, $"göğüs no {r.Bib} Tag List'te (koşu listesinde) yok — listeye eklenmedi"));
                continue;
            }
            string chip = r.ChipId.Trim();
            if (chip.Length == 0)
            {
                planned.Add(new PlannedAthlete(r, target?.Id ?? 0, target?.ChipId ?? "", 0));
                if (target is not null) touched.Add(target.Id);
                continue;
            }

            string key = ChipIds.Key(chip);
            byChip.TryGetValue(key, out var owner);
            if (target is not null && target.ChipId.Length > 0 && ChipIds.Key(target.ChipId) != key)
            {
                conflicts.Add(new MatchIssue(r, $"göğüs no {r.Bib} kayıtta chip {target.ChipId} ile eşli; listede chip {chip} yazıyor"));
                continue;
            }
            if (owner is not null && (target is null || owner.Id != target.Id))
            {
                if (owner.IsChipOnly && owner.Bib.Length == 0)
                {
                    // Göğüs numarasız Tag List kaydı: listede chip açıkça yazdığı için bu sporcuya bağlanır.
                    if (target is not null)
                    {
                        planned.Add(new PlannedAthlete(r, target.Id, owner.ChipId, owner.Id));
                        touched.Add(target.Id);
                    }
                    else planned.Add(new PlannedAthlete(r, owner.Id, owner.ChipId, 0));
                    touched.Add(owner.Id);
                    continue;
                }
                string who = owner.Bib.Length > 0 ? $"göğüs no {owner.Bib}" : "başka bir kayıt";
                conflicts.Add(new MatchIssue(r, $"chip {chip} kayıtta {who}{(owner.FullName.Length > 0 ? " (" + owner.FullName + ")" : "")} ile eşli"));
                continue;
            }
            planned.Add(new PlannedAthlete(r, target?.Id ?? 0, target?.ChipId.Length > 0 ? target.ChipId : chip, 0));
            if (target is not null) touched.Add(target.Id);
        }

        var chipsWithoutAthlete = existing.Where(a => a.IsChipOnly && !touched.Contains(a.Id)).ToList();
        var uniqueChips = existing.Where(a => a.ChipId.Length > 0).Select(a => ChipIds.Key(a.ChipId))
            .Concat(planned.Where(p => p.ChipId.Length > 0).Select(p => ChipIds.Key(p.ChipId)))
            .Distinct().Count();

        return new MatchPlan
        {
            Planned = planned,
            ChipsWithoutAthlete = chipsWithoutAthlete,
            DuplicateBibs = duplicates,
            ChipConflicts = conflicts,
            Invalid = invalid,
            TotalAthletes = rows.Count,
            UniqueChips = uniqueChips,
            RestrictedToTagList = restrictToExisting,
            NotInTagList = notInList,
            RunListCount = existing.Count(a => a.Bib.Length > 0),
            UnregisteredRemaining = existing.Where(a => a.Bib.Length > 0 && a.IsUnregistered && !touched.Contains(a.Id))
                .OrderBy(a => a.Bib, BibComparer.Instance).ToList(),
        };
    }

    /// <summary>
    /// Ek eşleştirme listesini (chip ↔ göğüs no) uygular: yalnızca chip'i BOŞ olan satırlara chip yazar.
    /// Farklı chip yazılı satırlar değiştirilmez (sayısı döner). Satır sırası kullanılmaz; yalnızca göğüs numarası.
    /// </summary>
    public static (List<SheetAthlete> Rows, int Assigned, int Skipped) ApplyChipMap(IReadOnlyList<SheetAthlete> rows, IReadOnlyList<TagListEntry> map)
    {
        var byBib = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in map.Where(e => e.Bib.Length > 0))
        {
            if (!byBib.TryAdd(e.Bib, e.ChipId) && ChipIds.Key(byBib[e.Bib]) != ChipIds.Key(e.ChipId)) ambiguous.Add(e.Bib);
        }
        int assigned = 0, skipped = 0;
        var result = rows.Select(r =>
        {
            if (!byBib.TryGetValue(r.Bib, out string? chip) || ambiguous.Contains(r.Bib)) return r;
            if (r.ChipId.Length == 0)
            {
                assigned++;
                return r with { ChipId = chip };
            }
            if (ChipIds.Key(r.ChipId) != ChipIds.Key(chip)) skipped++;
            return r;
        }).ToList();
        return (result, assigned, skipped);
    }
}

