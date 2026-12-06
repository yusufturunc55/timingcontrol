using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>Revizyon 23: kısa aktarım özetinin sayıları (uzun Windows mesaj kutusu yerine).</summary>
/// <param name="TotalReads">Ham dosyalardaki satır (okunmayan dosyalar hariç).</param>
/// <param name="Processed">Noktasına atanıp yeni ham kayıt olarak eklenen okuma.</param>
/// <param name="Skipped">IPICO paketi olmayan satır (başlık / boş alan).</param>
internal sealed record ImportCounts(int Athletes, int Chips, long TotalReads, long Processed, long Duplicates, long Unassigned, long UnknownChips, long Skipped)
{
    /// <summary>Dosya satırları sayaçlarla tutarlı mı (satır = işlenen + mükerrer + atanamayan + okunmayan).</summary>
    public bool Consistent => TotalReads == Processed + Duplicates + Unassigned + Skipped;
}

/// <summary>
/// Revizyon 23: YBT'nin koyu antrasit / turuncu görünümünde kısa aktarım özeti. Üstte yalnızca sayılar; teknik ayrıntılar (dosya listesi,
/// notlar, uyarılar) kapalı "Detaylar" bölümünde. Sayılar gerçek değerlerdir; tutarsızlık varsa açıkça yazılır.
/// </summary>
internal static class ImportSummaryDialog
{
    public static void Show(Window owner, string title, string subtitle, ImportCounts? counts, string details, IReadOnlyList<string>? highlights = null,
        int athletes = 0, int chips = 0)
    {
        var d = new FormDialog(title, owner, 620, "Tamam", showCancel: false);
        d.AddElement(new TextBlock
        {
            Text = subtitle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Foreground = (Brush)Application.Current.Resources["MutedBrush"],
        });
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var c = counts ?? new ImportCounts(athletes, chips, 0, 0, 0, 0, 0, 0);
        var all = new (string Label, long Value, string? Brush)[]
        {
            ("Sporcu", c.Athletes, null),
            ("Chip", c.Chips, null),
            ("Toplam ham okuma (satır)", c.TotalReads, null),
            ("İşlenen (noktasına eklendi)", c.Processed, "GreenBrush"),
            ("Mükerrer (tekrar / ham kopya)", c.Duplicates, null),
            ("Atanamayan (saklandı, sonuca girmedi)", c.Unassigned, c.Unassigned > 0 ? "AmberBrush" : null),
            ("— işlenenler içinde bilinmeyen chip okuması", c.UnknownChips, c.UnknownChips > 0 ? "AmberBrush" : null),
        };
        var rows = counts is null ? all[..2] : all;
        foreach (var (label, value, brush) in rows)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Margin = new Thickness(0, 2, 12, 2) };
            var v = new TextBlock
            {
                Text = value.ToString("N0"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 2),
                Foreground = (Brush)Application.Current.Resources[brush ?? "AccentBrush"],
            };
            Grid.SetRow(l, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            grid.Children.Add(l);
            grid.Children.Add(v);
        }
        d.AddElement(new Border
        {
            Child = grid, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.Resources["InputBrush"], BorderBrush = (Brush)Application.Current.Resources["BorderBrush"],
        });
        string check = counts is null ? "" : c.Consistent
            ? $"Satır denetimi: {c.TotalReads:N0} = {c.Processed:N0} işlenen + {c.Duplicates:N0} mükerrer + {c.Unassigned:N0} atanamayan + {c.Skipped:N0} okunmayan satır ✓"
            : $"SATIR DENETİMİ TUTMADI: {c.TotalReads:N0} satır ≠ {c.Processed:N0} + {c.Duplicates:N0} + {c.Unassigned:N0} + {c.Skipped:N0}. Ayrıntılar hata kayıtlarında.";
        if (check.Length > 0) d.AddElement(new TextBlock
        {
            Text = check, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
            Foreground = (Brush)Application.Current.Resources[c.Consistent ? "MutedBrush" : "RedBrush"],
        });
        foreach (string h in highlights ?? [])
        {
            d.AddElement(new TextBlock { Text = "• " + h, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
        }
        d.AddElement(new Expander
        {
            Header = "Detaylar", IsExpanded = false, Margin = new Thickness(0, 8, 0, 0), Foreground = (Brush)Application.Current.Resources["TextBrush"],
            Content = new TextBox
            {
                Text = details, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 260, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0),
                Background = (Brush)Application.Current.Resources["InputBrush"], Foreground = (Brush)Application.Current.Resources["TextBrush"],
            },
        });
        d.ShowDialog();
    }
}
