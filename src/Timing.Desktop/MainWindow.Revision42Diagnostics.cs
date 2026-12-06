using System.IO;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r42, --demo ile): "En Kısa Geçerli Derece" Saat / Dakika / Saniye girişi — Yeni Parkur Mesafesi / Yarış Grubu,
    /// mevcut mesafenin düzenlenmesi, Mesafe Düzenle ve Yarış Kurulum Sihirbazı gerçek pencerelerle. Değer saniye olarak saklanır;
    /// mevcut değer kutucuklara kayıpsız bölünür; hatalı kutucuk kaydedilmez; her mesafe bağımsız. Yalnızca simülasyon yarışı.
    /// </summary>
    public async Task<string> RunRevision42DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => Rt is { } r && r.Engine.Races.Count > 0, 30000);
        Pump();
        var rt = Rt!;
        Ok(rt.DataClass == Timing.Protocol.DataClass.Sim, "Simülasyon yarışı (gerçek veri kullanılmaz).");

        // ---- 1) Yeni Parkur Mesafesi / Yarış Grubu: varsayılan 00:00:00, saat 0 ile dakika + saniye
        var d = BuildEditRaceDialog(null, this, out var boxes);
        d.Show();
        await WaitFor(() => d.IsLoaded, 5000);
        Pump();
        string dialogText = string.Join(" | ", FindAll<TextBlock>(d).Select(t => t.Text));
        Ok(dialogText.Contains("En Kısa Geçerli Derece", StringComparison.Ordinal) && !dialogText.Contains("(sn)", StringComparison.Ordinal)
           && dialogText.Contains("Saat", StringComparison.Ordinal) && dialogText.Contains("Dakika", StringComparison.Ordinal) && dialogText.Contains("Saniye", StringComparison.Ordinal),
            "Yeni Parkur Mesafesi: \"En Kısa Geçerli Derece\" alanı Saat / Dakika / Saniye kutucuklarıyla (\"(sn)\" yok).");
        Ok(boxes.Parts == ("00", "00", "00"), $"Varsayılan değer 00:00:00 (kontrol kapalı): {boxes.Parts}.");
        SaveWindowImage(d, Path.Combine(outDir, "r42-01-yeni-mesafe.png"));
        var texts = FindAll<TextBox>(d).ToList();
        texts[0].Text = "R42 5K";
        texts[1].Text = "5000";
        boxes.SetParts("", "60", "0");
        string? bad = d.Validate!();
        Ok(bad is not null && bad.Contains("Dakika", StringComparison.Ordinal) && rt.Engine.Races.All(r => r.Name != "R42 5K"),
            $"Hatalı dakika (60) kaydedilmedi: \"{bad}\".");
        boxes.SetParts("0", "18", "30");
        string? saved = d.Validate!();
        d.Close();
        var k5 = rt.Engine.Races.FirstOrDefault(r => r.Name == "R42 5K");
        Ok(saved is null && k5 is { MinLapSeconds: 1110 }, $"5K: saat 0, 18 dk 30 sn → {k5?.MinLapSeconds} sn kaydedildi (1110).");

        // ---- 2) Uzun mesafe: saat + dakika + saniye; mevcut mesafe düzenlemesinde kutucuklar dolu gelir
        var d2 = BuildEditRaceDialog(null, this, out var boxes2);
        d2.Show();
        await WaitFor(() => d2.IsLoaded, 5000);
        Pump();
        var t2 = FindAll<TextBox>(d2).ToList();
        t2[0].Text = "R42 Maraton";
        t2[1].Text = "42195";
        boxes2.SetParts("2", "5", "7");
        string? saved2 = d2.Validate!();
        d2.Close();
        var mar = rt.Engine.Races.FirstOrDefault(r => r.Name == "R42 Maraton");
        Ok(saved2 is null && mar is { MinLapSeconds: 7507 }, $"Maraton: 2 sa 5 dk 7 sn → {mar?.MinLapSeconds} sn (7507).");
        var d3 = BuildEditRaceDialog(mar, this, out var boxes3);
        d3.Show();
        await WaitFor(() => d3.IsLoaded, 5000);
        Pump();
        Ok(boxes3.Parts == ("02", "05", "07"), $"Kayıtlı değer düzenleme penceresinde kayıpsız: {boxes3.Parts}.");
        SaveWindowImage(d3, Path.Combine(outDir, "r42-02-mesafe-duzenle-dialog.png"));
        d3.Close();
        Ok(rt.Engine.Races.Single(r => r.Id == k5!.Id).MinLapSeconds == 1110, "5K değeri maraton kaydından etkilenmedi (mesafe başına bağımsız).");

        // ---- 3) Mesafe Düzenle penceresi
        var editor = ShowDistanceEditor(mar!.Id, modal: false);
        await WaitFor(() => editor.IsLoaded, 5000);
        editor.AdvancedOpen = true;
        Pump();
        Ok(editor.MinLapBoxes.Parts == ("02", "05", "07") && editor.MinLapText == "02:05:07", $"Mesafe Düzenle: kutucuklar {editor.MinLapBoxes.Parts}.");
        SaveWindowImage(editor, Path.Combine(outDir, "r42-03-mesafe-duzenle.png"));
        editor.MinLapBoxes.SetParts("1", "0", "75");
        string? edErr = editor.SaveForDiagnostics();
        Ok(edErr is not null && edErr.Contains("Saniye", StringComparison.Ordinal) && rt.Engine.Races.Single(r => r.Id == mar.Id).MinLapSeconds == 7507,
            $"Mesafe Düzenle: hatalı saniye (75) kaydedilmedi: \"{edErr}\".");
        editor.MinLapBoxes.SetParts("1", "50", "0");
        string? edOk = editor.SaveForDiagnostics();
        Ok(edOk is null && rt.Engine.Races.Single(r => r.Id == mar.Id).MinLapSeconds == 6600, $"Mesafe Düzenle: 01:50:00 → {rt.Engine.Races.Single(r => r.Id == mar.Id).MinLapSeconds} sn.");
        editor.CloseForDiagnostics();

        // ---- 4) Yarış Kurulum Sihirbazı — Zamanlama adımı, gelişmiş ayarlar
        var w = ShowSetupWizard(SetupStep.Timing)!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        var expander = FindAll<Expander>(w).First();
        expander.IsExpanded = true;
        Pump();
        var wizardBoxes = FindAll<DurationBoxes>(w).ToList();
        var races = rt.Engine.Races.ToList();   // sihirbazla aynı sıra
        int marIndex = races.FindIndex(r => r.Id == mar.Id);
        Ok(wizardBoxes.Count == races.Count && marIndex >= 0 && wizardBoxes[marIndex].Parts == ("01", "50", "00"),
            $"Sihirbaz: {wizardBoxes.Count} mesafe için Saat / Dakika / Saniye; maraton {(marIndex >= 0 && marIndex < wizardBoxes.Count ? wizardBoxes[marIndex].Parts : default)}.");
        SaveWindowImage(w, Path.Combine(outDir, "r42-04-sihirbaz.png"));
        if (marIndex >= 0 && marIndex < wizardBoxes.Count)
        {
            wizardBoxes[marIndex].SetParts("1", "45", "30");
            ClickPageButton(w, "Zamanlama Ayarlarını Kaydet");
            Pump();
        }
        Ok(rt.Engine.Races.Single(r => r.Id == mar.Id).MinLapSeconds == 6330 && rt.Engine.Races.Single(r => r.Id == k5!.Id).MinLapSeconds == 1110,
            $"Sihirbaz: maraton 01:45:30 → {rt.Engine.Races.Single(r => r.Id == mar.Id).MinLapSeconds} sn; 5K değişmedi.");
        w.Close();

        // ---- 5) Erken finish okuması uyarısı: bir demo mesafesinde En Kısa Geçerli Derece en hızlı finişerin süresinin 1 dk üstüne
        //         çekilir → o finiş okumaları erken sayılır (finiş sayılmaz, ⚠). Ana tablodaki Gun Time ⚠ motorun sayacıyla tutarlı olmalı.
        rt.Engine.Recalculate();
        var finishers = rt.Engine.Races.Select(r => (Race: r, Best: rt.Engine.Athletes.Where(a => a.RaceId == r.Id)
            .Select(a => rt.Engine.GetResult(a.Id)?.GunTime).Where(g => g is not null).Select(g => g!.Value).DefaultIfEmpty(TimeSpan.Zero).Min()))
            .Where(x => x.Best > TimeSpan.Zero).OrderBy(x => x.Best).FirstOrDefault();
        long rawBefore = rt.Db.RawCount;
        if (finishers.Race is { } demoRace)
        {
            rt.SaveRace(rt.Engine.Races.Single(r => r.Id == demoRace.Id) with { MinLapSeconds = (int)finishers.Best.TotalSeconds + 60 });
        }
        rt.Engine.Recalculate();
        await Task.Delay(1500);
        Pump();
        var rows = Vm.Rows.ToList();
        int flaggedRows = rows.Count(r => r.GunTime.EndsWith(AthleteRow.SuspectMark, StringComparison.Ordinal));
        int flaggedResults = rows.Count(r => r.R.EarlyFinishReads > 0);
        bool textSame = rows.Where(r => r.R.EarlyFinishReads > 0).All(r => r.GunTime == TimeFormat.Gun(r.R.GunTime) + AthleteRow.SuspectMark);
        Ok(finishers.Race is not null && flaggedResults > 0 && rt.Db.RawCount >= rawBefore,
            $"{finishers.Race?.Name}: En Kısa Geçerli Derece {DurationInput.Text((int)finishers.Best.TotalSeconds + 60)} → {flaggedResults} sporcuda erken finish okuması işaretlendi; ham okuma silinmedi.");
        SaveWindowImage(this, Path.Combine(outDir, "r42-05-ana-tablo.png"));
        Ok(rows.Count > 0 && flaggedRows == flaggedResults && textSame,
            $"Ana tablo: Gun Time ⚠ satır {flaggedRows} = motorda erken finish okuması olan sporcu {flaggedResults} (süre metni değişmeden).");
        return report.ToString();
    }
}
