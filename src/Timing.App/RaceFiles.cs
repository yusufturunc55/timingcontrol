using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 21: yarış klasöründeki metin dosyalarının (EventData.txt, Contestants.txt, TagMap.txt, EventSettings.txt, QuickExport.csv,
/// YBT-Event.json) veritabanından (YBT.db, yetkili kaynak) üretilmesi. Biçimler eski programın dosyalarıyla uyumludur (aynı başlık ve alan
/// sırası); eski programda karşılığı olmayan YBT alanları ayrı ve sürümlü YBT-Event.json dosyasındadır. Üretim saf işlevdir (dosyaya yazmaz).
/// </summary>
public static class RaceFiles
{
    /// <summary>YBT-Event.json biçim sürümü.</summary>
    public const int ExtrasVersion = 1;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Clean(string? s, params char[] extra)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is ';' or '\r' or '\n' or '\t' || Array.IndexOf(extra, c) >= 0) sb.Append(' ');
            else sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static IEnumerable<Athlete> ByBib(IEnumerable<Athlete> athletes) =>
        athletes.OrderBy(a => long.TryParse(a.Bib, NumberStyles.None, Inv, out long n) ? n : long.MaxValue).ThenBy(a => a.Bib, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// EventData.txt: "Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints".
    /// Noktalar parkur sırasıyla "Ad^metre" (Start metresiz); Status 1; resmi start yoksa StartTimeInTicks 0.
    /// Mintime / Maxtime YBT'de saniye olarak yazılır (eski programdaki birimi doğrulanmadı; YBT kendi değerini YBT-Event.json'dan okur).
    /// </summary>
    public static string EventData(EventRuntime rt)
    {
        var sb = new StringBuilder();
        sb.Append("'You can use a \"\"'\"\" to comment.\r\n");
        sb.Append("'File should have the following makeup\r\n");
        sb.Append("'Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints\r\n");
        foreach (var race in rt.Engine.Races.OrderBy(r => r.SortOrder).ThenBy(r => r.Id))
        {
            var course = rt.GetCourse(race.Id).Points;
            bool startMats = course.Any(e => e.Point.Kind == PointKind.Start);
            var lastIdx = course.Count - 1; // Revizyon 31: yalnızca son nokta (mesafenin Finish'i) mesafe uzunluğunu alır
            var cps = course.Select((e, ci) =>
            {
                string n = Clean(e.Point.Name, '#', '^');
                double m = ci == lastIdx && e.Point.Kind == PointKind.Finish && race.DistanceM > 0 ? race.DistanceM : e.DistanceM;
                return e.Point.Kind == PointKind.Start || m <= 0 ? n : $"{n}^{m.ToString(Inv)}";
            });
            sb.Append(Clean(race.Name)).Append(";1;")
              .Append(race.MinLapSeconds.ToString(Inv)).Append(',').Append(race.MaxLapSeconds.ToString(Inv)).Append(',').Append(race.LapDistanceM.ToString(Inv)).Append(';')
              .Append(startMats ? "True" : "False").Append(';')
              .Append(Math.Max(1, race.Laps).ToString(Inv)).Append(';')
              .Append(race.LapType == LapType.LapTime ? "LapTime" : "Cumulative").Append(';')
              .Append((race.GunTime?.Ticks ?? 0).ToString(Inv)).Append(';')
              .Append(string.Join("#", cps)).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Contestants.txt: "Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State".
    /// Affiliation = ülke (yoksa kulüp); ExtraInfo = "Gender#…^Club#…^Group#…^Birth#…"; State = Normal / DNS / DNF / DQ.
    /// </summary>
    public static string Contestants(EventRuntime rt)
    {
        var races = rt.Engine.Races.ToDictionary(r => r.Id, r => r.Name);
        var groups = rt.Groups.ToDictionary(g => g.Id, g => g.Name);
        var sb = new StringBuilder();
        sb.Append("'You can use a \"\"'\"\" to comment.\r\n");
        sb.Append("'File should have the following makeup\r\n");
        sb.Append("'Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State\r\n");
        foreach (var a in ByBib(rt.Engine.Athletes))
        {
            bool country = a.Country.Trim().Length > 0;
            var extra = new List<string>();
            void Add(string key, string? value)
            {
                string v = Clean(value, '#', '^');
                if (v.Length > 0) extra.Add($"{key}#{v}");
            }
            Add("Gender", a.Gender);
            if (country) Add("Club", a.Club);
            Add("Group", groups.GetValueOrDefault(a.GroupId));
            Add("Birth", a.BirthDate);
            string state = a.StatusOverride switch
            {
                AthleteStatus.Dns => "DNS",
                AthleteStatus.Dnf => "DNF",
                AthleteStatus.Dsq => "DQ",
                _ => "Normal",
            };
            sb.Append(Clean(a.FirstName)).Append(";;").Append(Clean(a.LastName)).Append(';').Append(Clean(a.Bib)).Append(";0;")
              .Append(Clean(country ? a.Country : a.Club)).Append(';').Append(Clean(a.AgeCategory)).Append(';')
              .Append(Clean(races.GetValueOrDefault(a.RaceId))).Append(";;;").Append(string.Join("^", extra)).Append(';').Append(state).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>TagMap.txt: "Num,Tag" başlığı ve göğüs no, Chip ID satırları (chip'i olan sporcular, göğüs no sırasıyla).</summary>
    public static string TagMap(EventRuntime rt)
    {
        var sb = new StringBuilder("Num,Tag\r\n");
        foreach (var a in ByBib(rt.Engine.Athletes.Where(a => a.ChipId.Trim().Length > 0 && a.Bib.Trim().Length > 0)))
        {
            sb.Append(Clean(a.Bib, ',')).Append(',').Append(Clean(a.ChipId, ',')).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>EventSettings.txt: eski programın "anahtar,değer" biçimi. Eski yarıştan gelen satırlar korunur; YBT ayarları "YBT." önekli.</summary>
    public static string EventSettings(EventRuntime rt)
    {
        var sb = new StringBuilder("'Settings files, make sure you know what you are doing!\r\n");
        if (rt.Db.GetSetting("legacy_event_settings") is { Length: > 0 } legacy)
        {
            foreach (string line in legacy.Split('\n').Select(l => l.TrimEnd('\r')))
            {
                if (line.Trim().Length == 0 || line.TrimStart().StartsWith('\'') || line.StartsWith("YBT.", StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append(line).Append("\r\n");
            }
        }
        void Kv(string k, string v) => sb.Append("YBT.").Append(k).Append(',').Append(Clean(v, ',')).Append("\r\n");
        Kv("FormatVersion", ExtrasVersion.ToString(Inv));
        Kv("EventId", rt.Db.EventId);
        Kv("EventName", rt.Name);
        Kv("DataClass", rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK");
        Kv("TagCooldownSeconds", rt.CooldownSeconds.ToString(Inv));
        Kv("StartWindowSeconds", rt.StartWindowSeconds.ToString(Inv));
        Kv("ResultsFinal", rt.ResultsFinal ? "1" : "0");
        Kv("MainFinish", rt.MainFinish?.Name ?? "");
        return sb.ToString();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string? Iso(DateTime? t) => t?.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", Inv);

    /// <summary>
    /// YBT-Event.json: eski programda karşılığı olmayan YBT alanları (sürümlü). Parola / anahtar içermez.
    /// </summary>
    public static string Extras(EventRuntime rt)
    {
        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        var doc = new
        {
            format = "YBT-Event",
            version = ExtrasVersion,
            eventId = rt.Db.EventId,
            name = rt.Name,
            dataClass = rt.DataClass == DataClass.Sim ? "SIMULASYON" : "GERCEK",
            startWindowSeconds = rt.StartWindowSeconds,
            races = rt.Engine.Races.OrderBy(r => r.SortOrder).ThenBy(r => r.Id).Select(r => new
            {
                name = r.Name, sortOrder = r.SortOrder, distanceM = r.DistanceM, laps = r.Laps, gunTime = Iso(r.GunTime),
                lapType = r.LapType.ToString(), splitBase = r.SplitBase.ToString(), minLapSeconds = r.MinLapSeconds, maxLapSeconds = r.MaxLapSeconds,
                lapDistanceM = r.LapDistanceM, layout = r.Layout.ToString(), cooldownSeconds = r.CooldownSeconds, startWindowSeconds = r.StartWindowSeconds,
                course = rt.GetCourse(r.Id).Points.Select(e => new { point = e.Point.Name, kind = e.Point.Kind.ToString(), meters = e.DistanceM }),
            }),
            groups = rt.Groups.Select(g => new { name = g.Name, sortOrder = g.SortOrder, gunTime = Iso(g.GunTime) }),
            points = rt.Engine.Points.Select(p => new { name = p.Name, kind = p.Kind.ToString(), cooldownSeconds = p.CooldownSeconds }),
            readers = rt.Readers.Select(r => r.Config).Select(c => new
            {
                name = c.Name, host = c.Host, port = c.Port, point = points.TryGetValue(c.PointId, out var p) ? p.Name : "", enabled = c.Enabled,
                computerName = c.ComputerName, computerIp = c.ComputerIp,
            }),
        };
        return JsonSerializer.Serialize(doc, JsonOptions) + "\r\n";
    }

    /// <summary>
    /// QuickExport.csv: "Pl;Bib;Name;Distance;Affiliation;Category;GunTime;Result;FLap;&lt;noktalar…&gt;;CatPl". Result = Mat Time; nokta sütunları
    /// ana ekrandaki Geçiş Süreleri değerleridir (mesafenin Cumulative / Lap Time ayarıyla); geçilmemiş nokta boş. Sütunlar tüm parkurlardaki
    /// nokta adlarının birleşimidir (Start ilk, Finish son, aradakiler km sırasıyla).
    /// </summary>
    public static string QuickExport(EventRuntime rt)
    {
        var races = rt.Engine.Races.OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToList();
        var order = new Dictionary<string, (int Group, double Km)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in races)
        {
            foreach (var e in rt.GetCourse(r.Id).Points)
            {
                int g = e.Point.Kind == PointKind.Start ? 0 : e.Point.Kind == PointKind.Finish ? 2 : 1;
                string n = Clean(e.Point.Name);
                if (!order.TryGetValue(n, out var o) || (o.Group == g && e.DistanceM < o.Km)) order[n] = (g, e.DistanceM);
            }
        }
        var columns = order.OrderBy(kv => kv.Value.Group).ThenBy(kv => kv.Value.Km).Select(kv => kv.Key).ToList();
        var index = columns.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.OrdinalIgnoreCase);
        var layouts = races.ToDictionary(r => r.Id, r => rt.Engine.GetCourseLayout(r.Id));
        var raceOrder = races.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);

        var sb = new StringBuilder();
        sb.Append("Pl;Bib;Name;Distance;Affiliation;Category;GunTime;Result;FLap");
        foreach (string c in columns) sb.Append(';').Append(c);
        sb.Append(";CatPl\r\n");
        var rows = rt.Engine.Athletes.Where(a => a.RaceId != Race.Unassigned && raceOrder.ContainsKey(a.RaceId))
            .Select(a => (A: a, R: rt.Engine.GetResult(a.Id)))
            .Where(x => x.R is not null)
            .OrderBy(x => raceOrder[x.A.RaceId]).ThenBy(x => x.R!.OverallRank ?? int.MaxValue)
            .ThenBy(x => long.TryParse(x.A.Bib, NumberStyles.None, Inv, out long n) ? n : long.MaxValue).ThenBy(x => x.A.Bib, StringComparer.Ordinal);
        string raceName(int id) => races.First(r => r.Id == id).Name;
        foreach (var (a, r) in rows)
        {
            var cells = new string[columns.Count];
            if (r!.CoursePasses is { } passes && layouts.TryGetValue(a.RaceId, out var layout))
            {
                for (int i = 0; i < passes.Length && i < layout.Count; i++)
                {
                    if (passes[i] is TimeSpan t && index.TryGetValue(Clean(layout[i].Name), out int col)) cells[col] = TimeFormat.Duration(t);
                }
            }
            sb.Append(r.OverallRank?.ToString(Inv) ?? "").Append(';').Append(Clean(a.Bib)).Append(';').Append(Clean(a.FullName)).Append(';')
              .Append(Clean(raceName(a.RaceId))).Append(';').Append(Clean(a.Country.Length > 0 ? a.Country : a.Club)).Append(';').Append(Clean(a.AgeCategory)).Append(';')
              .Append(TimeFormat.Duration(r.GunTime)).Append(';').Append(TimeFormat.Duration(r.MatTime)).Append(';').Append(TimeFormat.Duration(r.FirstLap));
            foreach (string? c in cells) sb.Append(';').Append(c ?? "");
            sb.Append(';').Append(r.CategoryRank?.ToString(Inv) ?? "").Append("\r\n");
        }
        return sb.ToString();
    }
}
