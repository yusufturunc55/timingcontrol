using System.Text;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace App.Tests;

/// <summary>
/// Revizyon 13: gerçek yarışın tüm verileri yarış dosyasına (diskteki SQLite) yazılır; yarış kapatılıp dosya yeniden
/// açıldığında Tag List, StartList, mesafeler, gruplar, kategoriler, parkur / TP, reader ve bilgisayar atamaları, Gun Time,
/// manuel zamanlar, sonuçlar ve elle düzeltmeler aynen geri gelir; mükerrer kayıt oluşmaz. (Ayrı süreçlerle yapılan uçtan uca
/// sınama uygulamadaki --r13-create / --r13-verify tanılamasıdır.)
/// </summary>
[Trait("Kategori", "VeriGuvenligi")]
public class Revizyon13AppTests
{
    private static string Chip(int bib) => "05810000" + bib.ToString("D4");

    [Fact]
    public async Task Gercek_yarisin_tum_verileri_kapatip_acinca_aynen_geri_gelir()
    {
        using var dir = new TempDir();
        var log = new AppLog(dir.File("log"));
        string path = dir.File("kalici.tcc");
        string tagPath = dir.File("taglist.txt");
        var tl = new StringBuilder("Num,Tag\n");
        for (int b = 1; b <= 60; b++) tl.Append(b).Append(',').Append(Chip(b)).Append('\n');
        File.WriteAllText(tagPath, tl.ToString(), new UTF8Encoding(false));
        string[] dists = ["5K", "10K", "21K"];
        var gun = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Local);

        string before;
        await using (var rt = TestEvents.CreateNew(path, "Kalıcı", DataClass.Real, log, new RuntimeOptions()))
        {
            var (file, _) = rt.AttachTagList(tagPath);
            var (_, det) = rt.ReadTagMap(file.Id);
            Assert.Equal(60, rt.ApproveTagList(file.Id, det.Mapping!).Created);

            var csv = new StringBuilder("Göğüs No;Ad;Soyad;Cinsiyet;Kategori;Mesafe;Yarış Grubu;Kulüp\n");
            for (int b = 1; b <= 60; b++) csv.Append($"{b};Ad{b};Soyad{b};{(b % 2 == 0 ? "K" : "E")};{(b % 2 == 0 ? "K" : "E")}35-39;{dists[b % 3]};{(b <= 5 ? "Elite" : "Genel")};Kulüp{b % 4}\n");
            var data = TabularReader.Read(Encoding.UTF8.GetBytes(csv.ToString()));
            var sheet = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells));
            Assert.Equal(60, rt.ApplyAthleteMatch(rt.PlanAthleteMatch(sheet.Rows)).Updated);

            int Id(string n) => rt.Engine.Races.Single(r => r.Name == n).Id;
            var start = rt.Engine.Points.Single(p => p.Kind == PointKind.Start);
            var finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish);
            rt.SaveCourse(Id("21K"), [new(start.Id, "Start", PointKind.Start, 0), new(0, "TP 10K", PointKind.Checkpoint, 10000), new(finish.Id, "Finish", PointKind.Finish, 21097)]);
            var tp = rt.Engine.Points.Single(p => p.Name == "TP 10K");
            rt.SaveReader(new ReaderConfig(0, "TP-1", "10.0.0.5", 10000, tp.Id, true, ComputerName: "PC-TP", ComputerIp: "10.0.0.2", RaceId: Id("21K")));
            foreach (var d in dists) rt.SetGun(Id(d), gun, "test");
            rt.AddManualTime("3", start.Id, gun.AddSeconds(4), "start");
            rt.AddManualTime("3", finish.Id, gun.AddMinutes(30), "finish");
            rt.SaveAthlete(rt.Engine.FindByBib("9")! with { FirstName = "Düzeltildi" });
            rt.RecalculateNow();
            before = Snapshot(rt);
        }

        await using (var reopened = EventRuntime.Open(path, log, new RuntimeOptions()))
        {
            Assert.Equal(before, Snapshot(reopened));
            Assert.Equal(60, reopened.Engine.AthleteCount);
            Assert.Equal(60, reopened.Engine.Athletes.Select(a => a.Bib).Distinct().Count());
            Assert.Equal(60, reopened.Engine.Athletes.Select(a => ChipIds.Key(a.ChipId)).Distinct().Count());
            Assert.Equal(TimeSpan.FromMinutes(30), reopened.Engine.GetResult(reopened.Engine.FindByBib("3")!.Id)!.GunTime);
        }
    }

    private static string Snapshot(EventRuntime rt)
    {
        var races = rt.Engine.Races.ToDictionary(r => r.Id, r => r.Name);
        var lines = new List<string>();
        lines.AddRange(rt.Engine.Races.Select(r => $"R|{r.Name}|{r.DistanceM}|{r.GunTime:yyyy-MM-dd HH:mm:ss.fffffff}"));
        lines.AddRange(rt.Groups.Select(g => $"G|{g.Name}"));
        lines.AddRange(rt.Engine.Points.Select(p => $"P|{p.Name}|{p.Kind}|{p.DistanceM}"));
        foreach (var r in rt.Engine.Races) lines.AddRange(rt.GetCourse(r.Id).Points.Select(e => $"C|{r.Name}|{e.SortOrder}|{e.Point.Name}|{e.DistanceM}"));
        lines.AddRange(rt.Readers.Select(x => $"X|{x.Config.Name}|{x.Config.Host}|{x.Config.PointId}|{x.Config.ComputerName}|{x.Config.ComputerIp}|{x.Config.RaceId}"));
        lines.AddRange(rt.Db.GetTagListFiles().Select(f => $"T|{f.FileName}|{f.Sha256}"));
        lines.AddRange(rt.Db.GetManualTimes().Select(m => $"M|{m.Bib}|{m.PointId}|{m.Time:yyyy-MM-dd HH:mm:ss.fffffff}|{m.Note}"));
        foreach (var a in rt.Engine.Athletes)
        {
            var s = rt.Engine.GetResult(a.Id);
            lines.Add($"A|{a.Bib}|{a.ChipId}|{a.FirstName}|{a.LastName}|{races.GetValueOrDefault(a.RaceId)}|{a.GroupId}|{a.Gender}|{a.AgeCategory}|{a.Club}|{s?.Status}|{s?.GunTime}|{s?.MatTime}");
        }
        lines.Sort(StringComparer.Ordinal);
        return string.Join("\n", lines);
    }
}
