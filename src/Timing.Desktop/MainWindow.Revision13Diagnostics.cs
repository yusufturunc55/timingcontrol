using System.Globalization;
using System.IO;
using System.Text;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 13 — uçtan uca kalıcılık tanılaması. Aynı bellek oturumunda DEĞİL, ayrı süreçlerle çalışır:
/// <list type="number">
/// <item><c>--r13-create &lt;klasör&gt;</c>: program normal açılır (son yarış yok), gerçek yarış oluşturur, 200 kişilik Tag List
/// ve 200 kişilik StartList yükler, üç mesafe, TP noktaları, reader / bilgisayar ataması, Gun Time, manuel zaman, sporcu düzeltmesi
/// ve bir uygulama ayarı kaydeder; tüm durumun özetini <c>beklenen.txt</c> dosyasına yazar. Ardından ana pencere normal yoldan
/// kapatılır; <c>--r13-keep-open</c> verilirse program açık bekler (dış betik süreci zorla sonlandırır).</item>
/// <item><c>--r13-verify &lt;klasör&gt;</c>: yeni süreç; açılışta son yarış otomatik yüklenmeli. Diskten yüklenen durumun özeti
/// <c>bulunan.txt</c>'ye yazılır ve <c>beklenen.txt</c> ile satır satır karşılaştırılır.</item>
/// </list>
/// Yalnızca ayrı bir <c>--data-root</c> klasöründe çalışır; kullanıcının gerçek veri klasörüne dokunmaz. Reader'a bağlanılmaz,
/// donanıma komut gönderilmez.
/// </summary>
public partial class MainWindow
{
    private const string R13Race = "Kalıcılık Testi";
    private const int R13Count = 200;

    internal static string R13Chip(int bib) => "05810000" + bib.ToString("D4", CultureInfo.InvariantCulture);

    public async Task<string> RunRevision13CreateAsync(string outDir, bool openedAtStartup)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        Ok(!openedAtStartup && Rt is null, "Boş veri klasöründe açılış: açık yarış yok, yeni veritabanı oluşturulmadı.");

        // Girdi dosyaları: 200 kişilik Tag List (Num, Tag) ve 200 kişilik StartList (Excel, üç mesafe).
        string tagPath = Path.Combine(outDir, "taglist-200.txt");
        var tl = new StringBuilder("Num,Tag\n");
        for (int b = 1; b <= R13Count; b++) tl.Append(b).Append(',').Append(R13Chip(b)).Append('\n');
        File.WriteAllText(tagPath, tl.ToString(), new UTF8Encoding(false));
        string startPath = Path.Combine(outDir, "startlist-200.xlsx");
        string[] dists = ["5K", "10K", "21K"];
        string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Doğum Yılı", "Kategori", "Mesafe", "Yarış Grubu", "Ülke", "Kulüp"];
        Xlsx.Write(startPath, "StartList", header, Enumerable.Range(1, R13Count).Select(b => (IReadOnlyList<string>)
        [
            b.ToString(CultureInfo.InvariantCulture), "Ad" + b, "Soyad" + b, b % 2 == 0 ? "K" : "E", (1960 + b % 40).ToString(CultureInfo.InvariantCulture),
            (b % 2 == 0 ? "K" : "E") + (b % 3 == 0 ? "35-39" : "40-44"), dists[b % 3], b <= 10 ? "Elite" : "Genel", "TUR", b % 4 == 0 ? "Kalıcı Koşu Kulübü" : "",
        ]));

        // 1) Yeni yarış + Tag List (Yeni Yarış penceresinin kullandığı yol).
        var attached = await Vm.NewRaceAsync(R13Race, tagPath);
        var rt = Rt ?? throw new InvalidOperationException("Yarış oluşturulamadı.");
        var file = attached!.Value.File;
        var (_, detection) = rt.ReadTagMap(file.Id);
        var approval = await Task.Run(() => rt.ApproveTagList(file.Id, detection.Mapping!));
        Ok(approval.Created == R13Count && rt.Engine.AthleteCount == R13Count, $"Tag List onaylandı: {approval.Created} Kayıtsız satır.");

        // 2) StartList (Veri → İçe Aktar penceresinin kullandığı yol): mesafeler ve yarış grupları listeden oluşur.
        var data = TabularReader.Read(await File.ReadAllBytesAsync(startPath));
        var sheet = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells));
        var plan = rt.PlanAthleteMatch(sheet.Rows);
        var applied = await Task.Run(() => rt.ApplyAthleteMatch(plan));
        Ok(applied.Updated == R13Count && rt.Engine.AthleteCount == R13Count && rt.Engine.Races.Count == 3,
            $"StartList kaydedildi: {applied.Added} yeni, {applied.Updated} güncellendi; mesafeler: {string.Join(", ", rt.Engine.Races.Select(r => r.Name))}; gruplar: {string.Join(", ", rt.Groups.Select(g => g.Name))}.");

        // 3) Parkur ve TP noktaları (üç mesafe; ortak Start / Finish).
        int Id(string name) => rt.Engine.Races.Single(r => r.Name == name).Id;
        // Revizyon 15-B düzeltmesi: yeni yarışta yalnızca Finish vardır; Start'ı kullanıcı ekler (ilk parkurla oluşur, diğerleri ortak kullanır).
        var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
        rt.SaveCourse(Id("5K"), [new(0, "Start", PointKind.Start, 0), new(0, "TP 2.5K", PointKind.Checkpoint, 2500), new(finish.Id, finish.Name, PointKind.Finish, 5000)]);
        var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
        rt.SaveCourse(Id("10K"), [new(start.Id, start.Name, PointKind.Start, 0), new(0, "TP 5K", PointKind.Checkpoint, 5000), new(finish.Id, finish.Name, PointKind.Finish, 10000)]);
        // Revizyon 16: aynı reader'ı paylaşan "TP 5K" 21K'ya elle (PointId ile) eklenir; aynı ad kendiliğinden ortak nokta olmaz.
        int sharedTp5 = rt.Engine.Points.Single(p => p.Name == "TP 5K").Id;
        rt.SaveCourse(Id("21K"), [new(start.Id, start.Name, PointKind.Start, 0), new(sharedTp5, "TP 5K", PointKind.Checkpoint, 5000),
            new(0, "TP 10K", PointKind.Checkpoint, 10000), new(0, "TP 15K", PointKind.Checkpoint, 15000), new(finish.Id, finish.Name, PointKind.Finish, 21097)]);
        Ok(rt.Engine.Points.Count == 6 && dists.All(d => !rt.GetCourse(Id(d)).IsDefault), $"Parkurlar kaydedildi: {rt.Engine.Points.Count} nokta.");

        // 4) Reader ve bilgisayar atamaları (bağlanılmaz).
        var tp5 = rt.Engine.Points.Single(p => p.Name == "TP 5K");
        rt.SaveReader(new ReaderConfig(0, "Start-1", "192.168.10.11", 10000, start.Id, true, ComputerName: "PC-START", ComputerIp: "192.168.10.2"));
        rt.SaveReader(new ReaderConfig(0, "TP5-1", "192.168.10.12", 10000, tp5.Id, true, ComputerName: "PC-TP5", ComputerIp: "192.168.10.3", RaceId: Id("21K")));
        rt.SaveReader(new ReaderConfig(0, "Finish-1", "192.168.10.13", 10000, finish.Id, true, ComputerName: "PC-FINISH", ComputerIp: "192.168.10.4"));

        // 5) Yarış başlangıç saatleri (Gun), manuel zamanlar (geçiş, Gun / Mat Time, sonuç) ve sporcu düzeltmesi.
        var gun = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Local);
        foreach (var d in dists) rt.SetGun(Id(d), gun.AddMinutes(Array.IndexOf(dists, d) * 15), "r13-test");
        int manual = 0;
        foreach (var a in rt.Engine.Athletes.Where(a => int.Parse(a.Bib, CultureInfo.InvariantCulture) % 20 == 0).ToList())
        {
            var g = rt.Engine.Races.Single(r => r.Id == a.RaceId).GunTime!.Value;
            int b = int.Parse(a.Bib, CultureInfo.InvariantCulture);
            rt.AddManualTime(a.Bib, start.Id, g.AddSeconds(5 + b % 7), "r13 start matı");
            if (a.RaceId != Id("5K")) rt.AddManualTime(a.Bib, tp5.Id, g.AddMinutes(25).AddSeconds(b), "r13 TP");
            rt.AddManualTime(a.Bib, finish.Id, g.AddMinutes(50 + b % 30).AddSeconds(b), "r13 finish");
            manual++;
        }
        var fix = rt.Engine.FindByBib("7")!;
        rt.SaveAthlete(fix with { FirstName = "Düzeltilmiş", LastName = "Sporcu", Club = "Elle Düzeltildi" });
        rt.RecalculateNow();
        Ok(manual > 0 && rt.Engine.FindByBib("20") is { } a20 && rt.Engine.GetResult(a20.Id) is { FinishTime: not null },
            $"Gun Time 3 mesafeye verildi; {manual} sporcuya manuel start / TP / finish zamanı girildi; #7 elle düzeltildi.");

        // 6) Uygulama ayarı (ayarlar.json).
        Vm.Settings.BackupKeep = 9;
        Vm.Settings.LiveViewItems = 40;
        Vm.SaveSettings();

        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(2600); // kart sayaçları ve tablo 2 sn'lik yenilemede güncellenir
        Pump();
        string snapshot = R13Snapshot();
        File.WriteAllText(Path.Combine(outDir, "beklenen.txt"), snapshot, new UTF8Encoding(false));
        Ok(true, $"Durum özeti yazıldı: {snapshot.Split('\n').Length} satır (beklenen.txt). Yarış dosyası: {Vm.Settings.LastEventPath}");
        return report.ToString();
    }

    public async Task<string> RunRevision13VerifyAsync(string outDir, bool openedAtStartup)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        Ok(openedAtStartup && Rt is not null, $"Açılışta son yarış otomatik yüklendi: \"{Rt?.Name}\" ← {Vm.Settings.LastEventPath}");
        if (Rt is not { } rt) return report.ToString();

        await Task.Delay(2600);
        Pump();
        string found = R13Snapshot();
        File.WriteAllText(Path.Combine(outDir, "bulunan.txt"), found, new UTF8Encoding(false));
        string expectedPath = Path.Combine(outDir, "beklenen.txt");
        if (File.Exists(expectedPath))
        {
            var expected = File.ReadAllLines(expectedPath);
            var actual = found.Split('\n');
            var missing = expected.Except(actual).ToList();
            var extra = actual.Except(expected).ToList();
            Ok(missing.Count == 0 && extra.Count == 0 && expected.Length == actual.Length,
                $"Diskten yüklenen durum beklenenle aynı: {expected.Length} satır karşılaştırıldı" +
                (missing.Count + extra.Count > 0 ? $"; eksik {missing.Count}, fazla {extra.Count}. İlk fark: {missing.Concat(extra).First()}" : "."));
            foreach (string kind in new[] { "YARIS", "MESAFE", "GRUP", "NOKTA", "PARKUR", "READER", "TAGLIST", "SPORCU", "MANUEL", "SONUC", "HAM", "KART", "TABLO", "AYAR" })
            {
                int n = actual.Count(l => l.StartsWith(kind + "|", StringComparison.Ordinal));
                int e = expected.Count(l => l.StartsWith(kind + "|", StringComparison.Ordinal));
                Ok(n == e && n > 0, $"{kind}: {n} satır (beklenen {e}).");
            }
        }
        var bibs = rt.Engine.Athletes.GroupBy(a => a.Bib).Where(g => g.Count() > 1).Count();
        var chips = rt.Engine.Athletes.Where(a => a.ChipId.Length > 0).GroupBy(a => ChipIds.Key(a.ChipId)).Where(g => g.Count() > 1).Count();
        Ok(bibs == 0 && chips == 0, $"Mükerrer kayıt yok: {rt.Engine.AthleteCount} sporcu, yinelenen göğüs no {bibs}, yinelenen chip {chips}.");
        Ok(Vm.Rows.Count == rt.Engine.AthleteCount, $"Sporcu tablosu dolu: {Vm.Rows.Count} satır.");
        return report.ToString();
    }

    /// <summary>Açık yarışın ve ayarların sıralı metin özeti (iki ayrı süreçte karşılaştırmak için; yalnızca kalıcı veriler).</summary>
    private string R13Snapshot()
    {
        var rt = Rt!;
        var inv = CultureInfo.InvariantCulture;
        var races = rt.Engine.Races.ToDictionary(r => r.Id);
        var groups = rt.Groups.ToDictionary(g => g.Id);
        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        string R(int id) => races.TryGetValue(id, out var r) ? r.Name : id == 0 ? "-" : "?" + id;
        string G(int id) => groups.TryGetValue(id, out var g) ? g.Name : id == 0 ? "-" : "?" + id;
        string P(int id) => points.TryGetValue(id, out var p) ? p.Name : "?" + id;
        string T(DateTime? t) => t?.ToString("yyyy-MM-dd HH:mm:ss.fff", inv) ?? "";
        string S(TimeSpan? t) => t?.ToString("c", inv) ?? "";
        var lines = new List<string> { $"YARIS|{rt.Name}|{rt.DataClass}" };
        lines.AddRange(races.Values.Select(r => $"MESAFE|{r.Name}|{r.DistanceM}|{r.Laps}|{T(r.GunTime)}"));
        lines.AddRange(groups.Values.Select(g => $"GRUP|{g.Name}|{g.SortOrder}"));
        lines.AddRange(points.Values.Select(p => $"NOKTA|{p.Name}|{p.Kind}|{p.SortOrder}|{p.DistanceM}"));
        foreach (var r in races.Values)
        {
            var c = rt.GetCourse(r.Id);
            lines.AddRange(c.Points.Select(e => $"PARKUR|{r.Name}|{c.IsDefault}|{e.SortOrder}|{e.Point.Name}|{e.DistanceM}"));
        }
        lines.AddRange(rt.Readers.Select(x => x.Config).Select(c => $"READER|{c.Name}|{c.Host}|{c.Port}|{P(c.PointId)}|{c.Enabled}|{c.ComputerName}|{c.ComputerIp}|{R(c.RaceId)}"));
        lines.AddRange(rt.Db.GetTagListFiles().Select(f => $"TAGLIST|{f}"));
        foreach (var a in rt.Engine.Athletes)
        {
            lines.Add($"SPORCU|{a.Bib}|{a.ChipId}|{a.FirstName}|{a.LastName}|{R(a.RaceId)}|{G(a.GroupId)}|{a.Gender}|{a.AgeCategory}|{a.BirthDate}|{a.Country}|{a.Club}|{a.StatusOverride}");
            if (rt.Engine.GetResult(a.Id) is { } s)
            {
                lines.Add($"SONUC|{a.Bib}|{s.Status}|{S(s.GunTime)}|{S(s.MatTime)}|{T(s.FinishTime)}|{T(s.FirstPass)}|{T(s.LastPass)}|{s.OverallRank}|{s.CategoryRank}|{s.ReadCount}|{string.Join(";", s.Splits.Select(S))}");
            }
        }
        lines.AddRange(rt.Db.GetManualTimes().Select(m => $"MANUEL|{m.Bib}|{P(m.PointId)}|{T(m.Time)}|{m.Note}"));
        lines.Add($"HAM|{rt.Db.RawCount}");
        lines.AddRange(Vm.Races.Where(c => c.IsRace || c.IsAll).Select(c => $"KART|{c.Name}|{c.Registered}|{c.Started}|{c.Finished}"));
        lines.Add($"TABLO|{Vm.Rows.Count}");
        var s0 = Vm.Settings;
        lines.Add($"AYAR|BackupKeep={s0.BackupKeep}|LiveViewItems={s0.LiveViewItems}|Language={s0.Language}|TagCooldown={s0.TagCooldownSeconds}|LastEvent={s0.LastEventPath}");
        lines.Sort(StringComparer.Ordinal);
        return string.Join("\n", lines);
    }
}
