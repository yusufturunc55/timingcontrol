using System.Windows;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Revizyon 10 — mesafe kartlarında açılır parkur (Start / TP / Finish) listesi ve mesafe bazlı parkur düzenleme.</summary>
public partial class MainWindow
{
    /// <summary>Kartın sağındaki ok: parkur noktalarını açar/kapatır. Kartı seçmez (filtre değişmez).</summary>
    private void RaceExpand_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is RaceCard card) Vm.ToggleCourse(card);
    }


    /// <summary>Kartın düzenleme ikonu ya da karta çift tıklama: yalnızca o mesafenin küçük Mesafe Düzenle penceresi (Revizyon 14).</summary>
    private void EditCourse(Race race)
    {
        var rt = Rt!;
        try
        {
            ShowDistanceEditor(race.Id);
        }
        catch (Exception ex)
        {
            rt.LogError("Mesafe Düzenle penceresi hatası: " + race.Name, ex);
            FormDialog.Error(this, ex.Message);
        }
    }
}