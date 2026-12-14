using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 83: Rekor Ayarları. Dünya rekoru (uygulama düzeyi) ve parkur rekoru (yarışa özel) elle girilir ya da parkur rekoru geçmiş YBT
/// yarışlarının GERÇEK sonuçlarından seçilir. Derece yalnızca ortak Saat / Dakika / Saniye kutularıyla (<see cref="DegreeBoxes"/>); kaynak
/// zorunlu. Hiçbir rekor kendiliğinden eklenmez; kaynağı / kontrol tarihi olmayan rekor "doğrulanmadı" gösterilir.
/// </summary>
internal static class RecordSettingsDialog
{
    public static void Show(Window owner, EventRuntime rt, string appRoot, TrackRace race, GenderClass gender, HistoryAnalysis? history, AppLog log)
    {
        var world = RecordStore.LoadWorld(appRoot);
        var dlg = new FormDialog($"Rekor Ayarları — {race.Name} · {(gender == GenderClass.Female ? "Kadın" : "Erkek")}", owner, 620, "Kaydet");
        var kind = dlg.AddCombo("Rekor", [("Parkur rekoru (CR) — bu organizasyonun parkuru", (object?)RecordScope.Course), ("Dünya rekoru (WR) — yol yarışı", RecordScope.World)], RecordScope.Course);
        kind.Tag = "record:kind";
        var category = dlg.AddCombo("Kadın dünya rekoru biçimi", [("Karma yarış (mixed)", (object?)WomenRecordCategory.Mixed), ("Yalnız kadınların koştuğu yarış (women only)", WomenRecordCategory.WomenOnly)], WomenRecordCategory.Mixed);
        category.IsEnabled = gender == GenderClass.Female;
        var time = new DegreeBoxes { Tag = "record:time" };
        dlg.AddRow(("Rekor derecesi (Saat / Dakika / Saniye)", time));
        var holder = dlg.AddText("Rekor sahibi", "");
        holder.Tag = "record:holder";
        var country = dlg.AddText("Ülke", "");
        var date = dlg.AddText("Tarih", "");
        var source = dlg.AddText("Kaynak (zorunlu — doğrulanabilir resmi kaynak / YBT sonuç kaydı)", "");
        source.Tag = "record:source";
        var verified = dlg.AddText("Kaynağın kontrol edildiği tarih (boşsa \"güncelliği doğrulanmadı\" gösterilir)", "");
        var splitsNote = dlg.AddNote("Ara geçiş yok: sanal koşucu ortalama rekor temposuyla ilerler (\"modellenmiş tempo\" etiketiyle).");
        IReadOnlyList<RecordSplit> splits = [];
        double? exactSeconds = null;   // seçilen gerçek sonucun özgün hassasiyeti
        double meters = race.Meters;

        void Load(RecordInfo? r)
        {
            if (r is null)
            {
                time.Reset(TimeSpan.Zero);
                holder.Text = country.Text = date.Text = source.Text = verified.Text = "";
                splits = [];
                meters = race.Meters;
            }
            else
            {
                time.Value = TimeSpan.FromSeconds(Math.Floor(r.Seconds));
                holder.Text = r.Holder;
                country.Text = r.Country;
                date.Text = r.Date;
                source.Text = r.Source;
                verified.Text = r.VerifiedOn;
                splits = r.Splits;
                meters = r.Meters;
                exactSeconds = r.Seconds;
            }
            splitsNote.Text = splits.Count > 0
                ? $"{splits.Count} gerçek ara geçiş kayıtlı — sanal koşucu rekor sahibinin etap hızlarıyla ilerler."
                : "Ara geçiş yok: sanal koşucu ortalama rekor temposuyla ilerler (\"modellenmiş tempo\" etiketiyle).";
        }

        RecordInfo? Current() => (RecordScope)kind.SelectedValue! == RecordScope.Course
            ? rt.CourseRecordFor(race.Name, gender)
            : RecordStore.WorldFor(world, race.Meters, gender, (WomenRecordCategory)category.SelectedValue!);
        Load(Current());
        kind.SelectionChanged += (_, _) =>
        {
            exactSeconds = null;
            Load(Current());
        };
        category.SelectionChanged += (_, _) =>
        {
            exactSeconds = null;
            Load(Current());
        };

        // Geçmiş YBT yarışlarından parkur rekoru seçimi (gerçek sonuç + gerçek ara geçişler).
        var candidates = history?.Sources.SelectMany(s => s.Distances.Where(d => race.Meters > 0 && Math.Abs(d.Meters - race.Meters) / race.Meters <= 0.02)
                .SelectMany(d => d.Runners.Where(r => r.Gender == gender).Select(r => (Source: s, Dist: d, Runner: r))))
            .OrderBy(x => x.Runner.FinishSeconds).Take(15).ToList() ?? [];
        if (candidates.Count > 0)
        {
            dlg.AddNote("Geçmiş YBT yarışlarından seç (yalnızca parkur rekoru; aynı parkur olduğunu siz doğrulayın):");
            var pick = new ComboBox { Tag = "record:pick" };
            foreach (var c in candidates)
            {
                pick.Items.Add(new ComboBoxItem
                {
                    Content = $"{CourseTrackingWindow.Deg(c.Runner.FinishSeconds)}  {c.Runner.Name} ({c.Runner.Country})  —  {c.Source.EventName} / {c.Dist.Name} {c.Dist.Date}",
                    Tag = c,
                });
            }
            dlg.AddElement(pick);
            pick.SelectionChanged += (_, _) =>
            {
                if ((pick.SelectedItem as ComboBoxItem)?.Tag is not ValueTuple<HistorySource, HistoryDistance, HistoryRunner> sel) return;
                var (src, dist, run) = sel;
                kind.SelectedValue = RecordScope.Course;
                Load(new RecordInfo(RecordScope.Course, dist.Meters, gender, run.FinishSeconds, run.Name, run.Country, dist.Date,
                    $"YBT sonuç kaydı: {src.EventName} / {dist.Name}", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    [.. run.Fractions.Select((f, i) => new RecordSplit(f * dist.Meters, run.Seconds[i]))], Distance: race.Name));
            };
        }
        else
        {
            dlg.AddNote("Geçmiş YBT yarışlarından seçim için önce \"Geçmiş Analizi\" yapılmalı.");
        }

        RecordInfo? built = null;
        dlg.Validate = () =>
        {
            if (!time.TryGetValue(out var v, out string? err)) return err ?? "Derece geçersiz.";
            // Elle girişte tam saniye; seçilen gerçek sonuçta özgün hassasiyet korunur (değer değişmediyse).
            double seconds = exactSeconds is { } ex && Math.Floor(ex) == v.TotalSeconds ? ex : v.TotalSeconds;
            if (seconds != exactSeconds) splits = [];   // derece değiştiyse eski ara geçişler bu rekora ait değildir
            var k = (RecordScope)kind.SelectedValue!;
            built = new RecordInfo(k, meters, gender, seconds, holder.Text.Trim(), country.Text.Trim(), date.Text.Trim(), source.Text.Trim(), verified.Text.Trim(),
                splits, (WomenRecordCategory)category.SelectedValue!, race.Name);
            return built.Problem();
        };
        var delete = dlg.AddExtraButton("Bu Rekoru Kaldır", () =>
        {
            var k = (RecordScope)kind.SelectedValue!;
            if (k == RecordScope.Course) rt.DeleteCourseRecord(race.Name, gender);
            else RecordStore.SaveWorld(appRoot, [.. world.Where(r => r != RecordStore.WorldFor(world, race.Meters, gender, (WomenRecordCategory)category.SelectedValue!))]);
            log.Info($"Revizyon 83: {race.Name} {(k == RecordScope.Course ? "parkur" : "dünya")} rekoru kaldırıldı.");
            dlg.DialogResult = false;
        });
        delete.Tag = "record:delete";
        if (dlg.ShowDialog() != true || built is null) return;
        if (built.Kind == RecordScope.Course)
        {
            rt.SaveCourseRecord(built);
        }
        else
        {
            var old = RecordStore.WorldFor(world, race.Meters, gender, built.WomenCategory);
            RecordStore.SaveWorld(appRoot, [.. world.Where(r => r != old), built]);
            log.Info($"Revizyon 83: dünya rekoru kaydedildi — {race.Name}: {built.Holder}, {built.Seconds:0.##} sn (kaynak: {built.Source}).");
        }
    }
}
