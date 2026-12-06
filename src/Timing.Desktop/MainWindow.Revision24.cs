using System.Windows.Controls;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 24: sonuç tablosunun "Sırala" açılır kutusu (Göğüs No, Gun Time, Mat Time, Uyarılar, Eksik Kontrol Noktaları,
/// En Hızlı Etap). Yalnızca tablonun görünüm sırasını değiştirir: süzgeçler (mesafe, kategori, cinsiyet, ülke, durum, arama)
/// önce uygulanır, sonra görünen satırlar sıralanır. Sporcu verisi ve resmi sonuçlar değişmez.
/// Seçim aktif yarış için ayarlara (ayarlar.json) yazılır ve yarış yeniden açılınca geri yüklenir. Sütun başlığına
/// tıklamak açılır kutu seçimini kaldırır (sütun sıralaması geçerli olur).
/// </summary>
public partial class MainWindow
{
    private bool _sortComboSuppress;

    /// <summary>Aktif yarışın kayıtlı sıralama seçimi; yoksa null (sütun sıralaması).</summary>
    private ResultSortMode? SavedResultSort =>
        Rt is not null && ResultOrdering.TryParse(Vm.Settings.GetResultSort(Vm.Settings.LastEventPath), out var mode) ? mode : null;

    /// <summary>Tablo yeniden kurulurken: açılır kutu öğeleri (dil) ve kayıtlı seçim. Seçim varsa sütun sıralamasının yerine geçer.</summary>
    private bool ApplySavedResultSort()
    {
        _sortComboSuppress = true;
        try
        {
            SortLabel.Text = En ? "Sort" : "Sırala";
            SortCombo.ToolTip = En
                ? "Sorts the visible rows only (after the filters). Results are not changed. Clicking a column header sorts by that column."
                : "Yalnızca görünen satırların sırasını değiştirir (süzgeçlerden sonra). Sonuçlar değişmez. Sütun başlığına tıklamak o sütuna göre sıralar.";
            SortCombo.ItemsSource = ResultOrdering.Modes.Select(m => ResultOrdering.Label(m, En)).ToList();
            var mode = SavedResultSort;
            SortCombo.SelectedIndex = mode is { } m2 ? IndexOfMode(m2) : -1;
            if (mode is not { } selected || _view is null) return false;
            _view.CustomSort = new ResultModeComparer(selected);
            foreach (var c in AthleteGrid.Columns) c.SortDirection = null;
            return true;
        }
        finally
        {
            _sortComboSuppress = false;
        }
    }

    private static int IndexOfMode(ResultSortMode mode)
    {
        for (int i = 0; i < ResultOrdering.Modes.Count; i++)
        {
            if (ResultOrdering.Modes[i] == mode) return i;
        }
        return -1;
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sortComboSuppress || SortCombo.SelectedIndex < 0 || SortCombo.SelectedIndex >= ResultOrdering.Modes.Count) return;
        var mode = ResultOrdering.Modes[SortCombo.SelectedIndex];
        if (_view is not null)
        {
            _view.CustomSort = new ResultModeComparer(mode);
            foreach (var c in AthleteGrid.Columns) c.SortDirection = null;
            Vm.ReportVisibleCount(_view.Count);
        }
        if (Rt is null) return;
        Vm.Settings.SetResultSort(Vm.Settings.LastEventPath, mode.ToString());
        Vm.SaveSettings();
        Rt.LogInfo($"Sonuç tablosu sıralaması: {ResultOrdering.Label(mode)} ({mode}). Yalnızca görünüm; sonuçlar değişmedi.");
    }

    /// <summary>Sütun başlığıyla sıralanınca açılır kutu seçimi kaldırılır ve yarışın kaydı silinir.</summary>
    private void ClearResultSortSelection()
    {
        _sortComboSuppress = true;
        SortCombo.SelectedIndex = -1;
        _sortComboSuppress = false;
        if (Rt is null || Vm.Settings.GetResultSort(Vm.Settings.LastEventPath) is null) return;
        Vm.Settings.SetResultSort(Vm.Settings.LastEventPath, null);
    }
}
