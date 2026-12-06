using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Timing.Racing;

namespace Timing.App.Assistant;

/// <summary>Revizyon 26: yerel komut motorunun tanıdığı istekler. Tanınmayan istek <see cref="Unknown"/>: işlem yapılmaz.</summary>
public enum AssistantIntent
{
    Unknown,
    Help,
    Undo,
    EstimateMissing,
    ExportExcel,
    PointNoData,
    ReaderCheck,
    MissingAtPoint,
    AthletePasses,
    FinishWithoutStart,
    MissingCheckpoints,
    RecentFinishes,
    Duplicates,
    Audit,
    // Revizyon 29: veri işleme motoru / bütünlük
    WhyNoResults,
    IntegrityCheck,
    UnprocessedReads,
    SafeRepair,
    ChipCheck,
    ShowErrors,
    CompareLegacy,
}

/// <summary>Çözümlenmiş komut: istek + metinden çıkarılan varlıklar (nokta, mesafe, göğüs no, dakika, kesinti aralığı).</summary>
public sealed record ParsedCommand(AssistantIntent Intent, string Text, IReadOnlyList<TimingPoint> Points, Race? Race, string? Bib,
    int? Minutes, (TimeSpan From, TimeSpan To)? Window);

/// <summary>
/// Revizyon 26: Türkçe serbest yazımı kurallarla çözümler (büyük / küçük harf, Türkçe karakter ve ek farkları tolere edilir).
/// Yapay zekâ servisi gerektirmez; serbest metinden SQL ya da sistem komutu üretilmez — yalnızca sabit istek türlerinden biri seçilir,
/// nokta ve mesafe adları yarışın kendi kayıtlarıyla eşleştirilir.
/// </summary>
public static class AssistantParser
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Karşılaştırma için sade yazım: küçük harf, Türkçe karakterler ASCII, tek boşluk.</summary>
    public static string Norm(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text.ToLower(Tr))
        {
            sb.Append(ch switch
            {
                'ı' => 'i', 'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u',
                '’' or '`' or '´' => '\'',
                _ => ch,
            });
        }
        return Regex.Replace(sb.ToString().Replace("i̇", "i"), @"\s+", " ").Trim();
    }

    private static bool Has(string n, params string[] words) => words.Any(w => n.Contains(w, StringComparison.Ordinal));

    /// <summary>Ad metinde ayrı bir sözcük (ek alabilir) olarak geçiyor mu? Dönüş: eşleşmenin bitiş konumu, yoksa -1.</summary>
    private static int Find(string n, string name)
    {
        string key = Norm(name);
        if (key.Length == 0) return -1;
        var m = Regex.Match(n, @"(?<![\p{L}\p{N}])" + Regex.Escape(key) + @"(?![\p{N}])");
        return m.Success ? m.Index + m.Length : -1;
    }

    public static ParsedCommand Parse(string text, IReadOnlyList<TimingPoint> points, IReadOnlyList<Race> races)
    {
        string n = Norm(text);

        // Mesafe: adından sonra "yarış / mesafe / parkur / koşu / sporcu" gelirse kesin; nokta adıyla çakışmıyorsa adı yeterli.
        Race? race = null;
        Race? loose = null;
        foreach (var r in races.OrderByDescending(r => r.Name.Length))
        {
            int end = Find(n, r.Name);
            if (end < 0) continue;
            string after = n[end..].TrimStart('\'', ' ');
            if (Regex.IsMatch(after, @"^(\p{L}{0,6}\s)?(yaris|mesafe|parkur|kosu|sporcu|kategori)") || Regex.IsMatch(after, @"^(da|de|ta|te)ki"))
            {
                race = r;
                break;
            }
            loose ??= r;
        }

        // Noktalar: adı geçen tüm noktalar (aynı adlı farklı mesafe noktaları birlikte). Mesafe olarak kesinleşen ad nokta sayılmaz.
        var found = new List<TimingPoint>();
        foreach (var p in points.OrderByDescending(p => p.Name.Length))
        {
            if (race is not null && Norm(p.Name) == Norm(race.Name) && !Regex.IsMatch(n, Regex.Escape(Norm(p.Name)) + @"'?\s?(nokta|cp|tp|kontrol)")) continue;
            if (Find(n, p.Name) >= 0 && !found.Any(f => Norm(f.Name).Contains(Norm(p.Name), StringComparison.Ordinal) && Norm(f.Name) != Norm(p.Name))) found.Add(p);
        }

        string? bib = null;
        var bm = Regex.Match(n, @"(\d+)\s*(numarali|nolu|no'lu|no lu|numara|gogus)");
        if (!bm.Success) bm = Regex.Match(n, @"(?:gogus(?: no| numarasi)?|bib|sporcu)\s*[:#]?\s*(\d+)\b");
        if (bm.Success) bib = bm.Groups[1].Value;

        int? minutes = null;
        var mm = Regex.Match(n, @"son\s+(\d+)\s*(dk|dakika)");
        if (mm.Success) minutes = int.Parse(mm.Groups[1].Value, CultureInfo.InvariantCulture);

        (TimeSpan, TimeSpan)? window = null;
        var wm = Regex.Match(n, @"(\d{1,2})[:.](\d{2})\s*(?:-|–|ile|ila|ve)\s*(\d{1,2})[:.](\d{2})");
        if (wm.Success)
        {
            var a = new TimeSpan(int.Parse(wm.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(wm.Groups[2].Value, CultureInfo.InvariantCulture), 0);
            var b = new TimeSpan(int.Parse(wm.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(wm.Groups[4].Value, CultureInfo.InvariantCulture), 0);
            if (b > a) window = (a, b);
        }

        // Nokta komutlarında nokta yoksa, mesafe olarak alınmamış "gevşek" ad nokta da olabilir (ör. "10K noktası").
        var intent = Classify(n, found.Count > 0, bib is not null, minutes is not null);
        if (race is null && loose is not null && !found.Any(p => Norm(p.Name) == Norm(loose.Name))) race = loose;
        if (race is null && loose is not null && intent is AssistantIntent.MissingCheckpoints or AssistantIntent.Audit or AssistantIntent.FinishWithoutStart
            or AssistantIntent.ExportExcel or AssistantIntent.RecentFinishes)
        {
            race = loose;
        }
        return new ParsedCommand(intent, text, found, race, bib, minutes, window);
    }

    private static AssistantIntent Classify(string n, bool point, bool bib, bool minutes)
    {
        if (n.Length == 0) return AssistantIntent.Unknown;
        if (Has(n, "yardim", "neler yapabil", "ne yapabil", "komutlar")) return AssistantIntent.Help;
        if (Has(n, "geri al")) return AssistantIntent.Undo;
        // Revizyon 29 (önce: "hesapla" / "kontrol et" / "eksik" sözcükleri başka komutlarla çakışmasın)
        if (Has(n, "derece", "sonuc") && Has(n, "neden", "niye", "gelmedi", "gelmiyor", "olusmadi", "cikmadi")) return AssistantIntent.WhyNoResults;
        if (Has(n, "guvenli") && Has(n, "duzelt")) return AssistantIntent.SafeRepair;
        if (Has(n, "derece", "sonuc") && Has(n, "yeniden hesapla", "tekrar hesapla")) return AssistantIntent.SafeRepair;
        if (Has(n, "readerdata", "reader data", "ham dosya", "reader dosya") && Has(n, "tekrar degerlendir", "yeniden degerlendir", "yeniden oku", "tekrar oku", "yeniden isle", "tekrar isle")) return AssistantIntent.SafeRepair;
        if (Has(n, "islenmeyen", "islenmemis", "okunmayan", "okunmamis") && Has(n, "reader", "kayit", "dosya", "okuma")) return AssistantIntent.UnprocessedReads;
        if (Has(n, "chip") && Has(n, "eslestirme", "eslesme", "baglanti", "kontrol")) return AssistantIntent.ChipCheck;
        if (Has(n, "eski program", "quickexport", "eski sonuc") || Has(n, "karsilastir") && Has(n, "eski")) return AssistantIntent.CompareLegacy;
        if (Has(n, "veri hata", "butun hata", "tum hata", "hatalarini goster", "hatalari goster")) return AssistantIntent.ShowErrors;
        if (Has(n, "verilerini kontrol", "verileri kontrol", "veri kontrol", "butunluk", "verileri denetle", "verilerini denetle")) return AssistantIntent.IntegrityCheck;
        if (point && Has(n, "tahmin", "interpol", "doldur", "hesapla")) return AssistantIntent.EstimateMissing;
        if (Has(n, "excel", "xlsx") || (Has(n, "disa aktar", "disari aktar") && Has(n, "sonuc"))) return AssistantIntent.ExportExcel;
        if (point && Has(n, "veri gonder", "veri gelm", "veri yok", "okuma gelm", "neden")) return AssistantIntent.PointNoData;
        if (Has(n, "reader", "okuyucu", "anten") && Has(n, "baglanti", "kontrol", "durum", "bagli")) return AssistantIntent.ReaderCheck;
        if (point && Has(n, "eksik")) return AssistantIntent.MissingAtPoint;
        if (bib) return AssistantIntent.AthletePasses;
        if (Has(n, "start") && Has(n, "finish") && Has(n, "yapmadan", "olmadan", "almadan", "gecmeden", "okunmadan", "start yok", "starti yok", "startsiz"))
        {
            return AssistantIntent.FinishWithoutStart;
        }
        if (Has(n, "eksik kontrol", "eksik nokta", "eksik tp", "atlanan", "atlamis", "kontrol noktalarini")) return AssistantIntent.MissingCheckpoints;
        if (minutes && Has(n, "finish", "bitir")) return AssistantIntent.RecentFinishes;
        if (Has(n, "mukerrer", "tekrar eden", "cift kayit", "duplicate")) return AssistantIntent.Duplicates;
        if (Has(n, "uyari", "denetle", "denetim", "kontrol et", "sorun", "hata var")) return AssistantIntent.Audit;
        return AssistantIntent.Unknown;
    }
}
