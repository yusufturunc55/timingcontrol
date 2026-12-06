using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 49: arayüz ağacında güvenli gezinme — TEK ortak yol. Fare olaylarının <c>OriginalSource</c>'u bir metin parçası
/// (<see cref="System.Windows.Documents.Run"/>, Hyperlink, Span…) olabilir; bunlar görsel öğe (Visual / Visual3D) DEĞİLDİR ve
/// <see cref="VisualTreeHelper.GetParent"/> bunlarda "… bir Visual veya Visual3D değil" hatası fırlatır (0.10.5'e kadar Reader paneli ve
/// kurulum sihirbazında yaşanan hata). Kök neden her ekranın kendi ağaç yürüyüşünü yazmasıydı; artık bütün ekranlar bu sınıfı kullanır.
/// <c>VisualTreeHelper.GetParent</c> ve <c>ItemsControl.ContainerFromElement</c> bu dosya dışında kullanılmaz (mimari testi denetler).
/// </summary>
public static class UiTree
{
    /// <summary>Öğenin ebeveyni: görsel öğede görsel ağaç (yoksa mantıksal), metin parçasında mantıksal ağaç. Hiçbir öğe türünde hata fırlatmaz.</summary>
    public static DependencyObject? ParentOf(DependencyObject? element) => element switch
    {
        null => null,
        Visual or Visual3D => VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element),
        FrameworkContentElement fce => fce.Parent ?? LogicalTreeHelper.GetParent(element),
        ContentElement ce => ContentOperations.GetParent(ce) ?? LogicalTreeHelper.GetParent(element),
        _ => LogicalTreeHelper.GetParent(element),
    };

    /// <summary>Öğenin kendisi ve bütün ataları (kökten önce biter).</summary>
    public static IEnumerable<DependencyObject> SelfAndAncestors(object? start)
    {
        for (var d = start as DependencyObject; d is not null; d = ParentOf(d)) yield return d;
    }

    /// <summary>Öğenin kendisi ya da en yakın <typeparamref name="T"/> türündeki atası; <paramref name="stopAt"/> doğru dönerse arama orada biter.</summary>
    public static T? FindAncestor<T>(object? start, Func<DependencyObject, bool>? stopAt = null) where T : DependencyObject
    {
        foreach (var d in SelfAndAncestors(start))
        {
            if (d is T t) return t;
            if (stopAt?.Invoke(d) == true) return null;
        }
        return null;
    }

    /// <summary>Kaynağın kendisi ya da en yakın görsel atası (metin parçası tıklanınca onu içeren TextBlock).</summary>
    public static DependencyObject? NearestVisual(object? source) =>
        SelfAndAncestors(source).FirstOrDefault(d => d is Visual or Visual3D);

    /// <summary>Tıklanan öğeyi içeren liste / tablo satırı (DataGridRow, ListBoxItem…); kaynak metin parçası olsa da güvenli.</summary>
    public static DependencyObject? ContainerFor(ItemsControl owner, object? source) =>
        NearestVisual(source) is { } visual ? ItemsControl.ContainerFromElement(owner, visual) : null;
}
