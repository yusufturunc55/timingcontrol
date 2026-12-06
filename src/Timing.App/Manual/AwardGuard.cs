using Timing.Racing;

namespace Timing.App.Manual;

/// <summary>
/// Revizyon 34: mesafe başına ödül kuralları (ödül verilen sporcu sayısı). 0 = bu klasmanda ödül yok. Kayıt yoksa kurallar
/// TANIMLANMAMIŞ sayılır ve korumasız toplu derece hesaplaması yapılmaz. Sayılar kullanıcı tarafından girilir; programda sabit değer yoktur.
/// </summary>
/// <param name="Reserve">Sıralama kesin değilken her klasmanda ödül sırasının ardından ayrıca korunacak sıra sayısı (yedek pay).</param>
public sealed record AwardRules(int RaceId, int Overall, int Male, int Female, int AgeCategory, int Group, int Reserve,
    DateTime UpdatedUtc = default, string UpdatedBy = "")
{
    public bool AnyAward => Overall > 0 || Male > 0 || Female > 0 || AgeCategory > 0 || Group > 0;
}

public enum GenderClass
{
    Unknown = 0,
    Male = 1,
    Female = 2,
}

/// <summary>Ödül koruması altındaki sporcu: klasman sıraları ve koruma nedenleri.</summary>
public sealed record AwardRisk(int AthleteId, IReadOnlyList<string> Reasons);

/// <summary>Mesafe için ödül değerlendirmesi: koruma altındakiler ve herkesin geçici klasman sıraları (yalnızca bilgi).</summary>
public sealed class AwardEvaluation
{
    public required AwardRules Rules { get; init; }
    public required IReadOnlyDictionary<int, AwardRisk> Protected { get; init; }
    public required IReadOnlyDictionary<int, int> GenderRank { get; init; }
    public required IReadOnlyDictionary<int, int> GroupRank { get; init; }
    public bool IsProtected(int athleteId) => Protected.ContainsKey(athleteId);
}

/// <summary>
/// Revizyon 34: ödül ve kürsü sıralaması koruması. Toplu tahmini derece işleminden, ödül sırasında bulunan ya da girme ihtimali olan
/// sporcuları ayırır (yalnızca okur; DNS / DNF / DSQ yapmaz, resmi sıralamadan çıkarmaz).
/// <para>Klasmanlar: genel, erkek, kadın, yaş kategorisi (cinsiyet + yaş kategorisi — sonuç motorunun kategori sırasıyla aynı),
/// yarış grubu. Her klasmanda sınır = ödül sayısı + yedek pay.</para>
/// Geçici sıralama tek başına yeterli sayılmaz; şu sporcular da korunur:
/// <list type="bullet">
/// <item>Gun Time sırası ya da Mat Time sırası sınır içinde olan finişerler (kategori ödülleri Mat Time ile verilebilir).</item>
/// <item>Sınırdaki süreyle eşit süreli finişerler.</item>
/// <item>Üst sıralardaki finişerlerden parkuru eksik (kontrol noktası geçişi olmayan) olanların sayısı kadar aşağıdakiler: bu sporcuların
/// sonucu değişebileceğinden sıralama kesin değildir.</item>
/// <item>Henüz bitirmemiş (DNS / DNF / DSQ olmayan) sporculardan: klasmanda sınır kadar finiş yoksa hepsi (sıralama belirlenmedi);
/// varsa son gerçek geçişine kadar geçen süresi sınır süresinden kısa olanlar (bitirirse ödül sırasına girebilir).</item>
/// <item>Cinsiyet bilgisi tanınmayan sporcu erkek ve kadın klasmanlarının ikisinde de değerlendirilir.</item>
/// </list>
/// </summary>
public static class AwardGuard
{
    /// <summary>Cinsiyet metni: E / M / Erkek / Male → erkek; K / F / W / Kadın / Female / Woman → kadın; diğerleri bilinmiyor.</summary>
    public static GenderClass GenderOf(string? gender)
    {
        string g = (gender ?? "").Trim().ToUpperInvariant();
        if (g.Length == 0) return GenderClass.Unknown;
        if (g is "E" or "M" or "ERKEK" or "MALE" or "MAN" or "MEN" or "BAY") return GenderClass.Male;
        if (g is "K" or "F" or "W" or "KADIN" or "KADİN" or "FEMALE" or "WOMAN" or "WOMEN" or "BAYAN") return GenderClass.Female;
        return GenderClass.Unknown;
    }

    private sealed record Member(Athlete A, AthleteResult R, bool Finished, bool Out, bool Incomplete, TimeSpan? Elapsed);

    public static AwardEvaluation Evaluate(RaceEngine engine, AwardRules rules)
    {
        var members = new List<Member>();
        var gun = new Dictionary<int, DateTime?>();
        foreach (var a in engine.Athletes)
        {
            if (a.RaceId != rules.RaceId || a.IsUnregistered || engine.GetResult(a.Id) is not { } r) continue;
            bool finished = r.Status == AthleteStatus.Finished;
            bool @out = a.StatusOverride is AthleteStatus.Dns or AthleteStatus.Dnf or AthleteStatus.Dsq;
            // Parkur eksik: Start dışındaki noktalardan geçerli geçişi olmayan (finişerde atlanan kontrol noktası).
            bool incomplete = r.CourseReached is { } reached && reached.Skip(HasStart(engine, rules.RaceId) ? 1 : 0).Any(x => !x);
            TimeSpan? elapsed = null;
            if (engine.GetOfficialStart(a.Id) is DateTime g && r.CourseTimes is { } times)
            {
                var last = times.Where(t => t is not null).Select(t => t!.Value).DefaultIfEmpty().Max();
                if (last > g) elapsed = last - g;
            }
            members.Add(new Member(a, r, finished, @out, incomplete, elapsed));
        }

        var reasons = new Dictionary<int, List<string>>();
        void Add(int id, string why)
        {
            if (!reasons.TryGetValue(id, out var list)) reasons[id] = list = [];
            if (!list.Contains(why)) list.Add(why);
        }

        var genderRank = new Dictionary<int, int>();
        var groupRank = new Dictionary<int, int>();
        Check("Genel klasman", rules.Overall, members, null);
        Check("Erkek klasmanı", rules.Male, [.. members.Where(m => GenderOf(m.A.Gender) is GenderClass.Male or GenderClass.Unknown)], genderRank, GenderClass.Male);
        Check("Kadın klasmanı", rules.Female, [.. members.Where(m => GenderOf(m.A.Gender) is GenderClass.Female or GenderClass.Unknown)], genderRank, GenderClass.Female);
        foreach (var g in members.GroupBy(m => (m.A.Gender, m.A.AgeCategory)).Where(g => g.Key.AgeCategory.Length > 0))
        {
            Check($"Yaş kategorisi {g.Key.Gender} {g.Key.AgeCategory}".Replace("  ", " "), rules.AgeCategory, [.. g], null);
        }
        foreach (var g in members.Where(m => m.A.GroupId != RaceGroup.None).GroupBy(m => m.A.GroupId))
        {
            Check("Yarış grubu", rules.Group, [.. g], groupRank);
        }

        return new AwardEvaluation
        {
            Rules = rules,
            Protected = reasons.ToDictionary(kv => kv.Key, kv => new AwardRisk(kv.Key, kv.Value)),
            GenderRank = genderRank,
            GroupRank = groupRank,
        };

        void Check(string name, int awards, List<Member> pool, Dictionary<int, int>? rankOut, GenderClass? gender = null)
        {
            var byGun = pool.Where(m => m.Finished && m.R.GunTime is not null).OrderBy(m => m.R.GunTime).ThenBy(m => m.R.MatTime ?? TimeSpan.MaxValue)
                .ThenBy(m => m.A.Bib, StringComparer.Ordinal).ToList();
            if (rankOut is not null)
            {
                // Bilgi için sıra (cinsiyeti bilinmeyen sporcu kendi cinsiyet sırasına yazılmaz).
                int k = 0;
                foreach (var m in byGun)
                {
                    k++;
                    if (gender is null || GenderOf(m.A.Gender) == gender) rankOut[m.A.Id] = k;
                }
            }
            if (awards <= 0) return;
            int limit = awards + Math.Max(0, rules.Reserve);
            string label = $"{name} ilk {awards}" + (rules.Reserve > 0 ? $" (+{rules.Reserve} yedek)" : "");
            int uncertain = 0;
            TimeSpan? cutoff = null;
            for (int i = 0; i < byGun.Count; i++)
            {
                var m = byGun[i];
                int pos = i + 1;
                if (pos <= limit)
                {
                    Add(m.A.Id, $"{label}: Gun Time sırası {pos}");
                    if (pos == limit) cutoff = m.R.GunTime;
                }
                else if (cutoff is TimeSpan c && m.R.GunTime == c)
                {
                    Add(m.A.Id, $"{label}: sınırdaki süreyle eşit Gun Time");
                }
                else if (pos <= limit + uncertain)
                {
                    Add(m.A.Id, $"{label}: üst sıralarda parkuru eksik {uncertain} sporcu var, sıralama kesin değil (Gun Time sırası {pos})");
                }
                // Ödül sınırı içindeki parkuru eksik her sporcu sıralamadan düşebilir; o kadar sonraki sporcu ödül sırasına girebilir.
                // Yalnızca sınır içindekiler sayılır (sınır dışındaki eksik sporcu üst sıradakileri etkilemez; aksi halde reader arızasında
                // tüm sıralama korunur ve risk değerlendirmesi anlamsızlaşır).
                if (m.Incomplete && pos <= limit) uncertain++;
            }
            if (cutoff is null && byGun.Count > 0 && byGun.Count < limit) cutoff = null;
            var byMat = pool.Where(m => m.Finished && m.R.MatTime is not null).OrderBy(m => m.R.MatTime).ThenBy(m => m.A.Bib, StringComparer.Ordinal).ToList();
            for (int i = 0; i < byMat.Count && i < limit; i++) Add(byMat[i].A.Id, $"{label}: Mat Time sırası {i + 1}");

            foreach (var m in pool.Where(m => !m.Finished && !m.Out))
            {
                if (byGun.Count < limit)
                {
                    // Sınır kadar finiş yok: bitirirse ödül sırasına girebilir.
                    if (m.Elapsed is not null || m.R.Status == AthleteStatus.Started)
                    {
                        Add(m.A.Id, $"{label}: klasmanda yalnızca {byGun.Count} finiş var, ödül sıralaması henüz belirlenmedi");
                    }
                }
                else if (cutoff is TimeSpan c2 && (m.Elapsed is null ? m.R.Status == AthleteStatus.Started : m.Elapsed < c2))
                {
                    Add(m.A.Id, $"{label}: henüz bitirmedi; son gerçek geçişi ({Fmt(m.Elapsed)}) sınır süresinden ({Fmt(c2)}) kısa, bitirirse ödül sırasına girebilir");
                }
            }
        }
    }

    private static bool HasStart(RaceEngine engine, int raceId) => engine.GetCourseSlots(raceId) is { Count: > 0 } s && s[0].Role == PointKind.Start;

    private static string Fmt(TimeSpan? t) => t is TimeSpan v ? $"{(int)v.TotalHours}:{v.Minutes:00}:{v.Seconds:00}" : "—";
}
