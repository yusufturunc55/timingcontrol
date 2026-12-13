using System.Globalization;
using System.Text;
using Timing.Racing;

namespace Timing.App;

/// <summary>Revizyon 77: tamamlama kaynağındaki (StartList / eski program sporcu dosyası) bir satır. Email / Phone null = kaynakta bu alan yok.</summary>
public sealed record ContactSourceRow(int LineNo, string Bib, string FirstName, string LastName, string? Email, string? Phone);

/// <summary>Revizyon 77: kaynak satırının sporcuya uygulanmama nedeni.</summary>
public enum ContactSkipReason
{
    /// <summary>Göğüs numarası yarışta yok.</summary>
    BibNotFound,
    /// <summary>Göğüs numarası var ama ad / soyad kaynaktakiyle uyuşmuyor (yanlış kişiye yazılmasın).</summary>
    NameMismatch,
    /// <summary>Yarıştaki ya da kaynaktaki kayıtta ad / soyad yok; kimlik doğrulanamıyor.</summary>
    NoName,
    /// <summary>Göğüs numarası kaynakta birden fazla satırda; hangisinin doğru olduğu tahmin edilmez.</summary>
    DuplicateBib,
    /// <summary>Kaynaktaki e-posta değeri e-posta biçiminde değil (ör. eski programda bu alana ülke adı yazılmış).</summary>
    InvalidEmail,
    /// <summary>Kaynaktaki telefon değeri telefon biçiminde değil.</summary>
    InvalidPhone,
}

/// <summary>Revizyon 77: tamamlama planı. Hiçbir değer uydurulmaz; yalnızca boş alanlar doldurulur, dolu alan (elle girilmiş / düzeltilmiş) korunur.</summary>
public sealed class ContactBackfillResult
{
    public int SourceRows { get; init; }
    public int EmailInSource { get; init; }
    public int PhoneInSource { get; init; }
    public int EmailFilled { get; init; }
    public int PhoneFilled { get; init; }
    /// <summary>Sporcuda zaten aynı değer var.</summary>
    public int EmailSame { get; init; }
    public int PhoneSame { get; init; }
    /// <summary>Sporcuda farklı bir değer var — korunur, üzerine yazılmaz.</summary>
    public int EmailKept { get; init; }
    public int PhoneKept { get; init; }
    public required IReadOnlyDictionary<ContactSkipReason, int> Skipped { get; init; }
    /// <summary>Uygulanacak değişiklikler (sporcu no → yeni e-posta / telefon; değişmeyen alan mevcut değerdir).</summary>
    public required IReadOnlyList<(int AthleteId, string Email, string Phone)> Changes { get; init; }

    public int Skip(ContactSkipReason r) => Skipped.TryGetValue(r, out int n) ? n : 0;

    /// <summary>Günlük / rapor için özet (kişisel veri İÇERMEZ: yalnızca sayılar).</summary>
    public string Summary()
    {
        var parts = new List<string>
        {
            $"kaynak_satır={SourceRows}", $"kaynakta_eposta={EmailInSource}", $"kaynakta_telefon={PhoneInSource}",
            $"eposta_tamamlandı={EmailFilled}", $"telefon_tamamlandı={PhoneFilled}", $"eposta_aynı={EmailSame}", $"telefon_aynı={PhoneSame}",
            $"eposta_korundu={EmailKept}", $"telefon_korundu={PhoneKept}",
        };
        parts.AddRange(Enum.GetValues<ContactSkipReason>().Select(r => $"{r}={Skip(r)}"));
        return string.Join("; ", parts); // yalnızca tamsayılar (kültürden bağımsız biçim)
    }
}

/// <summary>
/// Revizyon 77: mevcut yarışta eksik e-posta / telefon alanlarını bir kaynaktan tamamlar.
///  • Eşleştirme GÖĞÜS NUMARASI + ad / soyad doğrulamasıyla (satır sırası kullanılmaz; ad uyuşmazsa yazılmaz).
///  • Yalnızca BOŞ alan doldurulur; dolu alan (elle girilmiş / düzeltilmiş) değişmez.
///  • Telefon METİN olarak, kaynakta yazıldığı gibi (baştaki 0 / +90 korunur); biçimi telefon olmayan değer yazılmaz.
///  • Derece, chip, kategori, mesafe, grup ve sıralama bu işlemle değişmez.
/// </summary>
public static class ContactBackfill
{
    /// <summary>E-posta biçimi: boşluksuz, tek "@", iki yanı dolu, alan adında nokta.</summary>
    public static bool IsEmail(string? text)
    {
        string t = (text ?? "").Trim();
        int at = t.IndexOf('@');
        if (t.Length < 5 || at <= 0 || at != t.LastIndexOf('@') || t.Any(char.IsWhiteSpace)) return false;
        string domain = t[(at + 1)..];
        int dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }

    /// <summary>Telefon biçimi: yalnızca rakam, boşluk, ( ) - . / ve en başta isteğe bağlı "+"; en az 7 rakam.</summary>
    public static bool IsPhone(string? text)
    {
        string t = (text ?? "").Trim();
        if (t.Length == 0) return false;
        int digits = 0;
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (char.IsAsciiDigit(c)) digits++;
            else if (c == '+' && i == 0) continue;
            else if (c is not (' ' or '(' or ')' or '-' or '.' or '/')) return false;
        }
        return digits >= 7;
    }

    /// <summary>Ad karşılaştırma anahtarı: Türkçe küçük harf, Türkçe karakterler sadeleştirilir, harf / rakam dışı atılır.</summary>
    public static string NameKey(string? text)
    {
        string lower = (text ?? "").Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        var sb = new StringBuilder(lower.Length);
        foreach (char c in lower.Normalize(NormalizationForm.FormC))
        {
            char m = c switch { 'ı' => 'i', 'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u', _ => c };
            if (char.IsLetterOrDigit(m)) sb.Append(m);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Aynı kişi mi: soyadlar aynı ve adlardan biri ötekinin başı (ikinci ad ayrı sütunda olabilir), ya da ad + soyad birleşimi aynı.
    /// İki taraftan birinde ad ve soyad yoksa null (doğrulanamaz).
    /// </summary>
    public static bool? SamePerson(Athlete athlete, ContactSourceRow row)
    {
        string af = NameKey(athlete.FirstName), al = NameKey(athlete.LastName), rf = NameKey(row.FirstName), rl = NameKey(row.LastName);
        if (af.Length + al.Length == 0 || rf.Length + rl.Length == 0) return null;
        if (af + al == rf + rl) return true;
        if (al.Length == 0 || al != rl || af.Length == 0 || rf.Length == 0) return false;
        return af.StartsWith(rf, StringComparison.Ordinal) || rf.StartsWith(af, StringComparison.Ordinal);
    }

    public static ContactBackfillResult Plan(IReadOnlyList<Athlete> athletes, IReadOnlyList<ContactSourceRow> rows)
    {
        var byBib = new Dictionary<string, Athlete>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in athletes.Where(a => a.Bib.Trim().Length > 0)) byBib.TryAdd(a.Bib.Trim(), a);
        var dupBibs = rows.Where(r => r.Bib.Trim().Length > 0).GroupBy(r => r.Bib.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skipped = Enum.GetValues<ContactSkipReason>().ToDictionary(r => r, _ => 0);
        var pending = new Dictionary<int, (string Email, string Phone)>();
        int emailIn = 0, phoneIn = 0, emailFilled = 0, phoneFilled = 0, emailSame = 0, phoneSame = 0, emailKept = 0, phoneKept = 0;

        foreach (var r in rows)
        {
            string email = (r.Email ?? "").Trim(), phone = (r.Phone ?? "").Trim();
            if (email.Length > 0) emailIn++;
            if (phone.Length > 0) phoneIn++;
            if (email.Length == 0 && phone.Length == 0) continue; // tamamlanacak bilgi yok
            string bib = r.Bib.Trim();
            if (dupBibs.Contains(bib)) { skipped[ContactSkipReason.DuplicateBib]++; continue; }
            if (!byBib.TryGetValue(bib, out var a)) { skipped[ContactSkipReason.BibNotFound]++; continue; }
            switch (SamePerson(a, r))
            {
                case null: skipped[ContactSkipReason.NoName]++; continue;
                case false: skipped[ContactSkipReason.NameMismatch]++; continue;
            }
            var (curEmail, curPhone) = pending.TryGetValue(a.Id, out var p) ? p : (a.Email, a.Phone);
            string newEmail = curEmail, newPhone = curPhone;
            if (email.Length > 0)
            {
                if (!IsEmail(email)) skipped[ContactSkipReason.InvalidEmail]++;
                else if (curEmail.Trim().Length == 0) { newEmail = email; emailFilled++; }
                else if (string.Equals(curEmail.Trim(), email, StringComparison.OrdinalIgnoreCase)) emailSame++;
                else emailKept++;
            }
            if (phone.Length > 0)
            {
                if (!IsPhone(phone)) skipped[ContactSkipReason.InvalidPhone]++;
                else if (curPhone.Trim().Length == 0) { newPhone = phone; phoneFilled++; }
                else if (curPhone.Trim() == phone) phoneSame++;
                else phoneKept++;
            }
            if (newEmail != a.Email || newPhone != a.Phone) pending[a.Id] = (newEmail, newPhone);
        }
        return new ContactBackfillResult
        {
            SourceRows = rows.Count,
            EmailInSource = emailIn,
            PhoneInSource = phoneIn,
            EmailFilled = emailFilled,
            PhoneFilled = phoneFilled,
            EmailSame = emailSame,
            PhoneSame = phoneSame,
            EmailKept = emailKept,
            PhoneKept = phoneKept,
            Skipped = skipped,
            Changes = [.. pending.Select(kv => (kv.Key, kv.Value.Email, kv.Value.Phone))],
        };
    }

    /// <summary>Eski program sporcu dosyası satırları (ikinci ad, yarışa aktarılırken olduğu gibi ada eklenir).</summary>
    public static List<ContactSourceRow> FromLegacy(IEnumerable<LegacyContestant> list) =>
        [.. list.Select(c => new ContactSourceRow(c.LineNo, c.Bib, string.Join(' ', new[] { c.FirstName, c.MiddleName }.Where(s => s.Length > 0)), c.LastName,
            c.Email, c.Phone))];

    /// <summary>StartList satırları; e-posta / telefon sütunu eşleştirilmemişse null.</summary>
    public static List<ContactSourceRow> FromSheet(IEnumerable<SheetAthlete> rows) =>
        [.. rows.Select(r => new ContactSourceRow(r.LineNo, r.Bib, r.FirstName, r.LastName, r.Email, r.Phone))];
}
