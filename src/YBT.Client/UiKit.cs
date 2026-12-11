using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.Desktop;

namespace Ybt.Client;

/// <summary>Revizyon 62: Client'ın ortak arayüz parçaları (ana YBT'nin tema fırçaları ve stilleriyle).</summary>
internal static class UiKit
{
    public static Brush B(string key) => Theme.Brush(key);

    /// <summary>Etiket + değer satırları için iki sütunlu tablo.</summary>
    public static Grid Rows() => new()
    {
        ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(210) }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } },
    };

    public static TextBlock AddRow(Grid grid, string label, string tag)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, Foreground = B("MutedBrush"), Margin = new Thickness(0, 3, 10, 3), TextWrapping = TextWrapping.Wrap };
        var v = new TextBlock { Text = "—", Foreground = B("TextBrush"), Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap, Tag = tag };
        Grid.SetRow(l, row);
        Grid.SetRow(v, row);
        Grid.SetColumn(v, 1);
        grid.Children.Add(l);
        grid.Children.Add(v);
        return v;
    }

    public static void Set(TextBlock block, string text, string brush = "TextBrush")
    {
        block.Text = text;
        block.Foreground = B(brush);
    }

    public static Button Button(string text, string tag, bool primary = false, string? glyph = null)
    {
        object content = text;
        if (glyph is not null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        var b = new Button { Content = content, Tag = tag, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        if (primary) b.Style = (Style)Application.Current.FindResource("PrimaryButton");
        return b;
    }
}
