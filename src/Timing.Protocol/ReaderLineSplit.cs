namespace Timing.Protocol;

/// <summary>
/// Revizyon 29: ham reader satırının (IPICO paketi + isteğe bağlı nokta / mesafe alanları) içerikle ayrıştırılması. Tüm ham satır
/// okuyucuları (FSLS, ReaderData, eski program dosyaları) bu kuralı kullanır; dosya adına bakılmaz.
/// <list type="bullet">
/// <item>Ham paket satırın başındaki harf / rakam dizisidir (IPICO paketleri yalnızca onaltılık karakter ve elle kayıtlarda "q" içerir).</item>
/// <item>Paketten hemen sonraki tek karakter ayırıcıdır: <c>;</c>, <c>:</c>, <c>,</c> ya da sekme (gerçek dosyalarda görülenler; ör.
/// "aa…4d85:Finish;Elites:Marathon:WHEELCHAIR"). Boşluk ayırıcı sayılmaz (cihaz günlüklerindeki serbest metin nokta adı olmasın).</item>
/// <item>Sonraki alanlar <c>;</c> ile ayrılır: 1. alan nokta adı, 2. alan mesafe adı ya da mesafe listesi (ayrıştırması
/// <see cref="RaceNames"/>).</item>
/// <item>Paketten sonra tanınmayan karakter gelirse satır nokta adı taşımıyor sayılmaz: ham paket olarak ÇÖZÜLMEZ (tanınmayan biçim
/// yorumlanmaz, satır "okunamayan" olarak raporlanır).</item>
/// </list>
/// </summary>
public static class ReaderLineSplit
{
    /// <summary>Ham paket ile nokta adı arasında kabul edilen ayırıcılar.</summary>
    public static readonly char[] Separators = [';', ':', ',', '\t'];

    /// <summary>Satırı (ham paket, ayırıcı, alanlar) olarak böler. Ham paket yoksa ya da paketten sonra tanınmayan karakter varsa false.</summary>
    public static bool TrySplit(string line, out string raw, out char? separator, out string[] fields)
    {
        raw = "";
        separator = null;
        fields = [];
        string t = line.Trim().TrimStart('\uFEFF');
        if (t.Length == 0) return false;
        bool quoted = t[0] == '"';
        int i = quoted ? 1 : 0, start = i;
        while (i < t.Length && char.IsAsciiLetterOrDigit(t[i])) i++;
        if (i == start) return false;
        raw = t[start..i];
        if (quoted && i < t.Length && t[i] == '"') i++;
        if (i >= t.Length) return true;
        char sep = t[i];
        if (Array.IndexOf(Separators, sep) < 0) return false;
        separator = sep;
        fields = t[(i + 1)..].Split(';').Select(x => x.Trim().Trim('"').Trim()).ToArray();
        return true;
    }

    /// <summary>
    /// Mesafe alanı: tek mesafe adı ("15.5K") ya da eski programın mesafe listesi ("Elites:Marathon:WHEELCHAIR", "5K|10K").
    /// Liste yalnızca ":" ve "|" ile ayrılır (virgül ondalık ayırıcı olabilir: "15,5K"). Alanın tamamı da aday olarak ilk sırada döner;
    /// eşleştirmeyi çağıran yapar (önce tam ad, sonra liste).
    /// </summary>
    public static IReadOnlyList<string> RaceNames(string? field)
    {
        if (string.IsNullOrWhiteSpace(field)) return [];
        string f = field.Trim();
        var parts = f.Split([':', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length <= 1 ? [f] : parts;
    }
}
