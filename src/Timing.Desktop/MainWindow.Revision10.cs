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

    /// <summary>Kartın sağındaki kalem: o mesafenin parkur düzenleme ekranını açar.</summary>
    private void RaceCourseEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!NeedEvent()) return;
        if (((FrameworkElement)sender).DataContext is RaceCard { IsRace: true } card
            && Rt!.Engine.Races.FirstOrDefault(r => r.Id == card.Id) is { } race)
        {
            EditCourse(race);
        }
    }

    /// <summary>Mesafe adı, uzunluk, tur ve parkur noktalarını (ad, tür, km, sıra) düzenleyen pencere.</summary>
    private void EditCourse(Race race, Window? owner = null)
    {
        var rt = Rt!;
        try
        {
            var d = new CourseEditorDialog(rt, race, owner ?? this);
            if (d.ShowDialog() == true) Vm.RefreshAllCourses();
        }
        catch (Exception ex)
        {
            rt.LogError("Parkur düzenleme ekranı hatası: " + race.Name, ex);
            FormDialog.Error(this, ex.Message);
        }
    }
}