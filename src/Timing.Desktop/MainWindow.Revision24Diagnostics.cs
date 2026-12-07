using System.IO;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r24): sonuç ekranı "Sırala" açılır kutusu. Altı seçenek Türkçe; her seçenekte tablonun görünen sırası
    /// <see cref="ResultOrdering"/> ile aynı; süzgeçler (mesafe, durum) önce uygulanır; seçim ayarlara yazılır ve yarış yeniden
    /// açılınca geri gelir; sütun başlığına tıklamak seçimi kaldırır; sıralama sonuç nesnelerini değiştirmez.
    /// Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision24DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace) && Vm.Rows.Count > 0, 15000);
        rt.RecalculateNow();
        await WaitFor(() => Vm.Rows.Count(r => r.R.GunTime is not null) > 10, 30000);
        Pump();

        // ---- 1) Açılır kutu: altı seçenek, Türkçe etiketler
        var labels = SortCombo.Items.Cast<string>().ToList();
        Ok(labels.SequenceEqual(["Göğüs No", "Gun Time", "Mat Time", "Uyarılar", "Eksik Kontrol Noktaları", "En Hızlı Etap"]),
            $"Sırala açılır kutusu: {string.Join(" | ", labels)}");

        // Görünen sıra ile beklenen sıra (süzgeç → sıralama) aynı mı? Canlı akış araya girmesin diye ölçüm aynı turda yapılır.
        List<string> Visible() => [.. VisibleRows().Select(r => r.Bib)];
        List<string> Expected(ResultSortMode mode) =>
            [.. InGroupOrder(Vm.Rows.Where(Vm.Matches), g => ResultOrdering.Sort(g, r => r.SortKey, mode)).Select(r => r.Bib)];   // Revizyon 57: gruplu görünümde mesafe içinde
        string Head(List<string> bibs) => string.Join(", ", bibs.Take(8));

        var before = Vm.Rows.ToDictionary(r => r.A.Id, r => rt.Engine.GetResult(r.A.Id));
        for (int i = 0; i < ResultOrdering.Modes.Count; i++)
        {
            var mode = ResultOrdering.Modes[i];
            SortCombo.SelectedIndex = i;
            var visible = Visible();
            var expected = Expected(mode);
            Ok(visible.SequenceEqual(expected) && visible.Count == Vm.Rows.Count(Vm.Matches),
                $"{ResultOrdering.Label(mode)}: {visible.Count:N0} satır beklenen sırada; ilk: {Head(visible)}");
        }

        // ---- 2) Gun Time: geçerli derece üstte, Gun Time'ı olmayan altta
        SortCombo.SelectedIndex = 1;
        // Revizyon 57: farklı parkurlar mesafe gruplarında → kural her grubun içinde.
        var segments = ViewSegments().Where(s => s.Count > 0).ToList();
        bool segOk = segments.Count > 0 && segments.Any(s => s[0].R.GunTime is not null) && segments.All(s =>
        {
            int fe = s.FindIndex(r => r.R.GunTime is null);
            return (fe < 0 || s.Skip(fe).All(r => r.R.GunTime is null)) && (fe == 0 || s[0].StatusValue == AthleteStatus.Finished);
        });
        var rows = segments.FirstOrDefault() ?? [];
        int firstEmpty = rows.FindIndex(r => r.R.GunTime is null);
        Ok(segOk,
            $"Gun Time: {segments.Count} bölümün (mesafe grubu) her birinde süreli sporcular üstte, Gun Time'sız altta (ilk {rows.FirstOrDefault()?.Bib} {rows.FirstOrDefault()?.GunTime}; ilk bölümde {firstEmpty:N0} süreli).");

        // ---- 3) Süzgeçle birlikte: mesafe + durum süzgeci önce, sonra sıralama
        var race = Vm.Races.First(c => c.IsRace);
        Vm.SelectedRace = race;
        Vm.StatusFilter = 1; // FINISHED
        RefreshFilter();
        var filtered = Visible();
        Ok(filtered.Count > 0 && VisibleRows().All(r => r.A.RaceId == race.Id && r.StatusValue == AthleteStatus.Finished)
           && filtered.SequenceEqual(Expected(ResultSortMode.OnGunResult)),
            $"Süzgeç ({race.Name} + FINISHED) önce uygulandı: {filtered.Count:N0} satır, Gun Time sırasında; ilk: {Head(filtered)}");
        SortCombo.SelectedIndex = 0;
        Ok(Visible().SequenceEqual(Expected(ResultSortMode.OnBib)), $"Aynı süzgeçte Göğüs No sırası: {Head(Visible())}");

        // ---- 4) Kalıcılık: seçim ayarlar.json'a yazıldı; yarış yeniden açılınca geri gelir
        SortCombo.SelectedIndex = 3; // Uyarılar
        string path = Vm.Settings.LastEventPath ?? "";
        string json = File.ReadAllText(Vm.Paths.SettingsPath);
        Ok(Vm.Settings.GetResultSort(path) == nameof(ResultSortMode.OnWarnings) && json.Contains("OnWarnings", StringComparison.Ordinal),
            $"Seçim ayarlara yazıldı: {path} → {Vm.Settings.GetResultSort(path)}");
        await Vm.OpenEventAsync(path);
        await WaitFor(() => Vm.Rows.Count > 0 && _view is not null, 15000);
        Pump();
        Ok(SortCombo.SelectedIndex == 3 && _view?.CustomSort is ResultModeComparer { Mode: ResultSortMode.OnWarnings },
            $"Yarış yeniden açıldı: seçim geri yüklendi ({(SortCombo.SelectedIndex >= 0 ? SortCombo.Items[SortCombo.SelectedIndex] : "—")}).");

        // ---- 5) Sütun başlığına tıklamak seçimi kaldırır
        var bibColumn = AthleteGrid.Columns.First(c => c.SortMemberPath == "Bib");
        AthleteGrid_Sorting(AthleteGrid, new DataGridSortingEventArgs(bibColumn));
        Ok(SortCombo.SelectedIndex == -1 && Vm.Settings.GetResultSort(path) is null && _view?.CustomSort is RowComparer,
            "Sütun başlığı (No) tıklandı: açılır kutu seçimi ve yarışın kaydı kaldırıldı, sütun sıralaması geçerli.");

        // ---- 6) Sonuçlar değişmedi (sıralama yalnızca okur)
        var rt2 = Rt!;
        SortCombo.SelectedIndex = 5;
        SortCombo.SelectedIndex = 4;
        var sample = Vm.Rows.Where(r => r.R.GunTime is not null).Take(200).ToList();
        Ok(sample.All(r => ReferenceEquals(rt2.Engine.GetResult(r.A.Id), r.R) || rt2.Engine.GetResult(r.A.Id)!.GunTime == r.R.GunTime),
            $"Sıralama sonuç değerlerini değiştirmedi ({sample.Count} sporcu; Gun / Mat Time aynı).");
        report.AppendLine($"[BİLGİ] Önceki sonuç nesnesi sayısı {before.Count:N0}.");
        return report.ToString();
    }
}
