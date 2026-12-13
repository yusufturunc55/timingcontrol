using System.Globalization;
using Timing.Racing;

namespace Timing.App;

/// <summary>Revizyon 20-B: eski programın EventData.txt dosyasındaki bir kontrol noktası ("5K^5000"; metre yazılmamışsa null).</summary>
public sealed record LegacyCheckpoint(string Name, int? Meters);

/// <summary>
/// Revizyon 20-B: EventData.txt satırı — "Distance;Status;Mintime,Maxtime,Lapdistance;StartMats;NoLaps;LapTimeType;StartTimeInTicks;CheckPoints".
/// Değerler dosyada yazıldığı gibi tutulur; anlamı doğrulanmamış alanlar (Status, NoLaps, Mintime / Maxtime birimi) hesaplamaya alınmaz.
/// </summary>
public sealed record LegacyDistance(string Name, string Status, string MinTime, string MaxTime, double LapDistanceM, bool StartMats, string NoLaps,
    string LapTimeType, long? StartTicks, IReadOnlyList<LegacyCheckpoint> Checkpoints)
{
    /// <summary>Resmi başlangıç (StartTimeInTicks; .NET tick, yerel saat — reader saatleriyle aynı düzlem). Yoksa / geçersizse null.</summary>
    public DateTime? GunTime => StartTicks is > 0 and < 3155378975999999999 ? new DateTime(StartTicks.Value) : null;

    /// <summary>Parkur uzunluğu: son noktanın (Finish) metresi; yazılmamışsa 0 (tahmin edilmez).</summary>
    public int DistanceM => Checkpoints.Count > 0 ? Checkpoints[^1].Meters ?? 0 : 0;
}

/// <summary>
/// Revizyon 20-B: Contestants.txt satırı — "Firstname;Middlename;Lastname;Bibnumber;Lapcorrection;Affiliation;Category;Distance;Email;Phone;ExtraInfo;State".
/// ExtraInfo "Anahtar#Değer^Anahtar#Değer" biçimindedir (ör. "Gender#Male^City#…").
/// Revizyon 77: Email / Phone alanları dosyada yazıldığı gibi (metin) tutulur; eski program operatörün eşleştirmesine göre bu alanlara başka
/// bilgi (ör. ülke adı) yazmış olabilir — kullanılmadan önce <see cref="ContactBackfill.IsEmail"/> / <see cref="ContactBackfill.IsPhone"/> ile denetlenir.
/// </summary>
public sealed record LegacyContestant(string FirstName, string MiddleName, string LastName, string Bib, string LapCorrection, string Affiliation,
    string Category, string Distance, string ExtraInfo, string State, int LineNo, string Email = "", string Phone = "")
{
    public string Extra(string key)
    {
        foreach (string part in ExtraInfo.Split('^'))
        {
            int i = part.IndexOf('#');
            if (i > 0 && string.Equals(part[..i].Trim(), key, StringComparison.OrdinalIgnoreCase)) return part[(i + 1)..].Trim();
        }
        return "";
    }

    /// <summary>Durum (State): Normal → null; DNS / DNF / DQ (DSQ) → ilgili durum. Tanınmayan değer null (değiştirilmez) ve raporlanır.</summary>
    public AthleteStatus? Status => State.Trim().ToUpperInvariant() switch
    {
        "DNS" => AthleteStatus.Dns,
        "DNF" => AthleteStatus.Dnf,
        "DQ" or "DSQ" => AthleteStatus.Dsq,
        _ => null,
    };

    public bool StateKnown => State.Trim().ToUpperInvariant() is "" or "NORMAL" or "DNS" or "DNF" or "DQ" or "DSQ";
}

/// <summary>Revizyon 20-B: QuickExport.csv'deki eski sonuç (yalnızca karşılaştırma için; YBT sonuçlarını değiştirmez).</summary>
public sealed record LegacyResult(string Bib, string Distance, TimeSpan? GunTime, TimeSpan? Result)
{
    /// <summary>Revizyon 29: "Pl" sütunu (sıra ya da DQ / DNF / DNS); yoksa boş.</summary>
    public string Place { get; init; } = "";

    /// <summary>Revizyon 29: ara geçiş sütunları (sütun adı → süre); boş hücre null.</summary>
    public IReadOnlyDictionary<string, TimeSpan?> Splits { get; init; } = new Dictionary<string, TimeSpan?>();
}

/// <summary>Revizyon 20-B: eski programın yarış dosyalarını çözer. Dosyalar yalnızca okunur.</summary>
public static class LegacyFormats
{
    private static IEnumerable<(string Text, int LineNo)> DataLines(IEnumerable<string> lines)
    {
        int no = 0;
        foreach (string raw in lines)
        {
            no++;
            string t = raw.Trim().TrimStart('﻿').Trim();
            if (t.Length == 0 || t.StartsWith('\'')) continue; // ' ile başlayan satırlar açıklamadır
            yield return (t, no);
        }
    }

    public static List<LegacyDistance> ParseEventData(IEnumerable<string> lines, List<string> problems)
    {
        var list = new List<LegacyDistance>();
        foreach (var (t, no) in DataLines(lines))
        {
            string[] f = t.Split(';');
            if (f.Length < 8 || f[0].Trim().Length == 0)
            {
                problems.Add($"EventData.txt {no}. satır okunamadı (8 alan bekleniyor): \"{Short(t)}\"");
                continue;
            }
            string[] times = f[2].Split(',');
            // Revizyon 49: YBT tur uzunluğunu ondalıklı yazar (43-C, InvariantCulture "400.5"); eski program tamsayı yazar. Tamsayı okuma ondalığı 0 yapıyordu.
            double lapDistance = times.Length > 2 && double.TryParse(times[2].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double ld) && ld > 0 ? ld : 0;
            long? ticks = long.TryParse(f[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long tk) && tk > 0 ? tk : null;
            var checkpoints = new List<LegacyCheckpoint>();
            foreach (string cp in string.Join(";", f.Skip(7)).Split('#', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = cp.Split('^');
                string name = p[0].Trim();
                if (name.Length == 0) continue;
                int? meters = p.Length > 1 && int.TryParse(p[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m >= 0 ? m : null;
                checkpoints.Add(new LegacyCheckpoint(name, meters));
            }
            if (checkpoints.Count == 0) problems.Add($"EventData.txt {no}. satır (\"{f[0].Trim()}\"): kontrol noktası yok.");
            list.Add(new LegacyDistance(f[0].Trim(), f[1].Trim(), times[0].Trim(), times.Length > 1 ? times[1].Trim() : "", lapDistance,
                string.Equals(f[3].Trim(), "True", StringComparison.OrdinalIgnoreCase), f[4].Trim(), f[5].Trim(), ticks, checkpoints));
        }
        return list;
    }

    public static List<LegacyContestant> ParseContestants(IEnumerable<string> lines, List<string> problems)
    {
        var list = new List<LegacyContestant>();
        int bad = 0;
        foreach (var (t, no) in DataLines(lines))
        {
            string[] f = t.Split(';');
            string F(int i) => i < f.Length ? f[i].Trim() : "";
            if (f.Length < 4 || F(3).Length == 0)
            {
                if (bad++ < 5) problems.Add($"Contestants.txt {no}. satır: göğüs numarası yok, aktarılmadı: \"{Short(t)}\"");
                continue;
            }
            list.Add(new LegacyContestant(F(0), F(1), F(2), F(3), F(4), F(5), F(6), F(7), F(10), F(11), no, F(8), F(9)));
        }
        if (bad > 5) problems.Add($"Contestants.txt: toplam {bad} satırda göğüs numarası yok.");
        return list;
    }

    /// <summary>QuickExport.csv: başlıktaki "Bib", "Distance", "GunTime", "Result" sütunları (sıra sabit değildir). Başlık yoksa boş liste.</summary>
    public static List<LegacyResult> ParseQuickExport(IReadOnlyList<string> lines)
    {
        var list = new List<LegacyResult>();
        if (lines.Count == 0) return list;
        string[] head = lines[0].TrimStart('\uFEFF').Split(';').Select(h => h.Trim()).ToArray();
        int Col(string name) => Array.FindIndex(head, h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        int bib = Col("Bib"), dist = Col("Distance"), gun = Col("GunTime"), result = Col("Result"), place = Col("Pl");
        if (bib < 0 || gun < 0) return list;
        // Revizyon 29: ara geçiş sütunları — bilinen bilgi sütunları dışındaki, GunTime'dan sonraki sütunlar (ör. Start, 5KM, TP1, Finish).
        var known = new HashSet<string>(["Pl", "Bib", "Name", "Distance", "Affiliation", "Category", "GunTime", "Result", "FLap", "CatPl", "Gender", "Club", "Country"],
            StringComparer.OrdinalIgnoreCase);
        var splitCols = Enumerable.Range(0, head.Length).Where(i => i > gun && head[i].Length > 0 && !known.Contains(head[i])).ToList();
        foreach (string line in lines.Skip(1))
        {
            string[] f = line.Split(';');
            if (f.Length <= Math.Max(bib, gun) || f[bib].Trim().Length == 0) continue;
            var splits = new Dictionary<string, TimeSpan?>(StringComparer.OrdinalIgnoreCase);
            foreach (int i in splitCols) splits[head[i]] = i < f.Length ? ParseDuration(f[i]) : null;
            list.Add(new LegacyResult(f[bib].Trim(), dist >= 0 && dist < f.Length ? f[dist].Trim() : "", ParseDuration(f[gun]),
                result >= 0 && result < f.Length ? ParseDuration(f[result]) : null)
            {
                Place = place >= 0 && place < f.Length ? f[place].Trim() : "",
                Splits = splits,
            });
        }
        return list;
    }

    /// <summary>"2:08:45", "0:02:23", "2:08:45.12" biçimindeki süre; okunamazsa null.</summary>
    public static TimeSpan? ParseDuration(string text)
    {
        string t = text.Trim().Replace(',', '.');
        if (t.Length == 0) return null;
        string[] p = t.Split(':');
        if (p.Length is < 2 or > 3) return null;
        if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)) return null;
        if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)) return null;
        double c = 0;
        if (p.Length == 3 && !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out c)) return null;
        return p.Length == 3 ? TimeSpan.FromHours(a) + TimeSpan.FromMinutes(b) + TimeSpan.FromSeconds(c) : TimeSpan.FromMinutes(a) + TimeSpan.FromSeconds(b);
    }

    private static string Short(string t) => t.Length > 60 ? t[..60] + "…" : t;
}

/// <summary>Revizyon 20-B: eski program yarış klasörünün taranmış hali. Hiçbir dosya değiştirilmez.</summary>
/// <param name="ReaderFiles">Ham reader veri adayı TXT dosyaları (ReaderData ve alt klasörleri; klasör kökündeki tanınmayan TXT dosyaları).</param>
/// <param name="Skipped">Ham ölçüm verisi olarak işlenmeyenler (Export, Import, TMP, QuickExport.csv).</param>
/// <param name="Other">Tanınmayan diğer dosyalar (değiştirilmez, silinmez).</param>
public sealed record LegacyFolderScan(string Folder, string? EventData, string? EventSettings, string? Contestants, string? TagMap, string? QuickExport,
    string? ReaderDataDir, IReadOnlyList<string> ReaderFiles, IReadOnlyList<string> Skipped, IReadOnlyList<string> Other);

public static class LegacyRaceFolder
{
    public const string EventDataFile = "EventData.txt";
    private static readonly string[] KnownFiles = [EventDataFile, "EventSettings.txt", "Contestants.txt", "TagMap.txt", "QuickExport.csv"];
    private static readonly string[] SkippedDirs = ["Export", "Import", "TMP", "Temp"];
    // Revizyon 23: YBT'nin kendi dosyaları (yerinde dönüştürülmüş klasör) tanınmayan dosya olarak raporlanmaz.
    private static readonly string[] YbtFiles = ["YBT.db", "YBT.db-shm", "YBT.db-wal", "YBT.db-journal", "YBT-Event.json", "YBT.db" + Timing.Storage.RaceLock.Extension];
    private static readonly string[] YbtDirs = ["Backup"];

    /// <summary>Klasörde (büyük / küçük harf duyarsız) adı verilen dosya; yoksa null.</summary>
    public static string? FindFile(string folder, string name) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Eski program yarış klasörü: kökte EventData.txt bulunur.</summary>
    /// <remarks>Revizyon 21: YBT yarış klasörü (YBT.db) de EventData.txt içerir; eski program klasörü sayılmaz.</remarks>
    public static bool IsRaceFolder(string folder) => FindFile(folder, EventDataFile) is not null && !Timing.Storage.RaceFolder.IsRaceFolder(folder);

    private static bool IsSkippedName(string name) =>
        SkippedDirs.Any(d => string.Equals(name, d, StringComparison.OrdinalIgnoreCase)) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kök altındaki eski program yarış klasörleri (en fazla <paramref name="maxDepth"/> düzey; yarış klasörünün içine inilmez).</summary>
    public static List<string> FindRaceFolders(string root, int maxDepth = 3)
    {
        var found = new List<string>();
        void Walk(string dir, int depth)
        {
            IEnumerable<string> subs;
            try
            {
                subs = Directory.EnumerateDirectories(dir).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
            foreach (string sub in subs.Order(StringComparer.OrdinalIgnoreCase))
            {
                // Revizyon 21: YBT yarış klasörü de EventData.txt yazar; YBT.db varsa eski program klasörü değildir (biçim kendiliğinden ayrılır).
                if (Timing.Storage.RaceFolder.IsRaceFolder(sub)) continue;
                if (IsRaceFolder(sub)) found.Add(sub);
                else if (depth < maxDepth) Walk(sub, depth + 1);
            }
        }
        if (Directory.Exists(root)) Walk(root, 1);
        return found;
    }

    public static LegacyFolderScan Scan(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"Klasör bulunamadı: {folder}");
        var readerFiles = new List<string>();
        var skipped = new List<string>();
        var other = new List<string>();
        foreach (string file in Directory.EnumerateFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(file);
            if (YbtFiles.Any(y => string.Equals(y, name, StringComparison.OrdinalIgnoreCase))) continue;
            if (string.Equals(name, "QuickExport.csv", StringComparison.OrdinalIgnoreCase)) skipped.Add(name + " (yalnızca karşılaştırma)");
            else if (KnownFiles.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))) continue;
            else if (IsSkippedName(name)) skipped.Add(name);
            else if (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) readerFiles.Add(file); // FSLS değilse aktarımda "FSLS değil" diye raporlanır
            else other.Add(name);
        }
        string? readerDir = Directory.EnumerateDirectories(folder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "ReaderData", StringComparison.OrdinalIgnoreCase));
        foreach (string dir in Directory.EnumerateDirectories(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (dir == readerDir) continue;
            string name = Path.GetFileName(dir);
            if (YbtDirs.Any(y => string.Equals(y, name, StringComparison.OrdinalIgnoreCase))) continue;
            if (IsSkippedName(name)) skipped.Add(name + Path.DirectorySeparatorChar);
            else other.Add(name + Path.DirectorySeparatorChar);
        }
        if (readerDir is not null) CollectReaderFiles(readerDir, folder, readerFiles, skipped, other);
        return new LegacyFolderScan(folder, FindFile(folder, EventDataFile), FindFile(folder, "EventSettings.txt"), FindFile(folder, "Contestants.txt"),
            FindFile(folder, "TagMap.txt"), FindFile(folder, "QuickExport.csv"), readerDir, readerFiles, skipped, other);
    }

    private static void CollectReaderFiles(string dir, string root, List<string> files, List<string> skipped, List<string> other)
    {
        foreach (string file in Directory.EnumerateFiles(dir).Order(StringComparer.OrdinalIgnoreCase))
        {
            string rel = Path.GetRelativePath(root, file);
            if (IsSkippedName(Path.GetFileName(file))) skipped.Add(rel);
            else if (file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) files.Add(file);
            else other.Add(rel);
        }
        foreach (string sub in Directory.EnumerateDirectories(dir).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (IsSkippedName(Path.GetFileName(sub))) skipped.Add(Path.GetRelativePath(root, sub) + Path.DirectorySeparatorChar);
            else CollectReaderFiles(sub, root, files, skipped, other);
        }
    }

    /// <summary>Dosyayı paylaşımlı, yalnızca okuma kipinde satır satır okur (dosya kilitlenmez, değiştirilmez).</summary>
    public static List<string> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }
}
