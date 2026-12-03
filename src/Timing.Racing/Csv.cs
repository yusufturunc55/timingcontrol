using System.Text;

namespace Timing.Racing;

public sealed record ImportedAthlete(string Bib, string ChipId, string FirstName, string LastName, string RaceName,
    string Country, string Club, string Gender, string AgeCategory);

public sealed record ImportResult(List<ImportedAthlete> Athletes, List<string> Warnings, bool Rejected = false);

/// <summary>Basit, bağımlılıksız CSV okuma/yazma. Ayırıcı (; , ya da sekme) başlık satırından algılanır.</summary>
public static class Csv
{
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["bib"] = ["bib", "gogus", "göğüs", "gogus_no", "göğüs no", "numara", "no"],
        ["chip"] = ["chip", "chip_id", "chipid", "chip id", "tag", "tag_id"],
        ["first"] = ["ad", "isim", "first_name", "firstname", "first name", "name"],
        ["last"] = ["soyad", "soyisim", "last_name", "lastname", "last name", "surname"],
        ["race"] = ["mesafe", "yaris", "yarış", "kategori_yaris", "race", "distance", "event"],
        ["country"] = ["ulke", "ülke", "country", "nat", "nationality"],
        ["club"] = ["kulup", "kulüp", "club", "team", "takim", "takım"],
        ["gender"] = ["cinsiyet", "gender", "sex"],
        ["age"] = ["yas_kategorisi", "yaş kategorisi", "kategori", "age_category", "age category", "category", "agegroup"],
    };

    public static ImportResult ImportAthletes(TextReader reader, bool strict = false)
    {
        var athletes = new List<ImportedAthlete>();
        var warnings = new List<string>();
        string? header = reader.ReadLine();
        if (header is null)
        {
            warnings.Add("Dosya boş.");
            return new ImportResult(athletes, warnings);
        }

        char delimiter = new[] { ';', ',', '\t' }.OrderByDescending(d => header.Count(c => c == d)).First();
        var columns = Split(header, delimiter).Select(h => h.Trim().Trim('﻿').ToLowerInvariant()).ToList();
        int Col(string key) => columns.FindIndex(c => Aliases[key].Contains(c));
        int iBib = Col("bib"), iChip = Col("chip"), iFirst = Col("first"), iLast = Col("last"), iRace = Col("race"),
            iCountry = Col("country"), iClub = Col("club"), iGender = Col("gender"), iAge = Col("age");

        if (iBib < 0)
        {
            warnings.Add("Başlık satırında göğüs numarası sütunu (bib / gogus) bulunamadı. Hiçbir kayıt alınmadı.");
            return new ImportResult(athletes, warnings);
        }

        var seenBibs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenChips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int lineNo = 1;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var f = Split(line, delimiter);
            string Get(int i) => i >= 0 && i < f.Count ? f[i].Trim() : "";

            string bib = Get(iBib);
            string chip = Get(iChip).ToLowerInvariant();
            if (bib.Length == 0)
            {
                warnings.Add($"Satır {lineNo}: göğüs numarası boş, atlandı.");
                continue;
            }
            if (!seenBibs.Add(bib))
            {
                warnings.Add($"Satır {lineNo}: göğüs numarası {bib} yineleniyor, atlandı.");
                continue;
            }
            if (chip.Length > 0 && !seenChips.Add(chip))
            {
                warnings.Add($"Satır {lineNo}: chip {chip} başka bir sporcuda da var; bu sporcunun chip'i boş bırakıldı.");
                chip = "";
            }
            if (strict)
            {
                // Katı mod: chip biçimi ve mesafe adı da denetlenir.
                if (chip.Length > 0 && (chip.Length != 12 || !chip.All(char.IsAsciiHexDigit)))
                {
                    warnings.Add($"Satır {lineNo}: chip \"{chip}\" 12 hex karakter değil.");
                }
                if (Get(iRace).Length == 0) warnings.Add($"Satır {lineNo}: mesafe boş.");
            }
            athletes.Add(new ImportedAthlete(bib, chip, Get(iFirst), Get(iLast), Get(iRace), Get(iCountry), Get(iClub), Get(iGender), Get(iAge)));
        }
        if (strict && warnings.Count > 0)
        {
            warnings.Insert(0, "Katı yükleme modu: dosyada sorun bulunduğu için hiçbir kayıt alınmadı.");
            return new ImportResult([], warnings, Rejected: true);
        }
        return new ImportResult(athletes, warnings);
    }

    public static List<string> Split(string line, char delimiter)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == delimiter)
            {
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    public static string Escape(string field, char delimiter = ';')
    {
        if (field.IndexOfAny([delimiter, '"', '\r', '\n']) < 0) return field;
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Türkçe Excel ile doğrudan açılan biçim: noktalı virgül, UTF-8 BOM.</summary>
    public static StreamWriter CreateWriter(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void WriteRow(TextWriter writer, IEnumerable<string> fields) =>
        writer.WriteLine(string.Join(';', fields.Select(f => Escape(f))));
}
