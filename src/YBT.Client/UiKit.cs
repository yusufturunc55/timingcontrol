using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.Desktop;

namespace Ybt.Client;

/// <summary>Revizyon 62: Client'ın ortak arayüz parçaları (ana YBT'nin tema fırçaları ve stilleriyle).</summary>
internal static class UiKit
{
    public const string NotDeveloped = "Henüz geliştirilmedi";

    public static Brush B(string key) => Theme.Brush(key);

    public static Border Panel(string title, UIElement content, string? glyph = null)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        if (glyph is not null)
        {
            head.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 15,
                Foreground = B("AccentBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            });
        }
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
        var stack = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        stack.Children.Add(head);
        stack.Children.Add(content);
        return new Border
        {
            Background = B("PanelBrush"), BorderBrush = B("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 12, 12), Child = stack,
        };
    }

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

    public static Button ToolButton(string text, string glyph, string tag)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.FindResource("ToolButton") };
        b.Tag = glyph;
        b.Uid = tag;
        return b;
    }

    /// <summary>Excel tarzı (ince beyaz çizgili) boş tablo + üstünde "Henüz geliştirilmedi" açıklaması. Sahte satır EKLENMEZ.</summary>
    public static Grid NotDevelopedTable(string tag, string note, params string[] headers)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, Tag = tag, MinHeight = 120, HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = Array.Empty<object>(),
        };
        foreach (var h in headers) grid.Columns.Add(new DataGridTextColumn { Header = h, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        GridLook.Apply(grid);
        var host = new Grid();
        host.Children.Add(grid);
        host.Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 30, 0, 0),
            Background = B("Panel2Brush"), BorderBrush = B("AmberBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(14, 8, 14, 8),
            Child = new TextBlock { Text = NotDeveloped + " — " + note, Foreground = B("AmberBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 560, Tag = tag + ":note" },
        });
        return host;
    }

    public static Border Banner(string text, string brush, string tag) => new()
    {
        Background = B("Panel2Brush"), BorderBrush = B(brush), BorderThickness = new Thickness(1, 1, 1, 1), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 12, 12),
        Child = new TextBlock { Text = text, Foreground = B(brush), TextWrapping = TextWrapping.Wrap, Tag = tag },
    };

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} gün {t.Hours} sa {t.Minutes} dk" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} sa {t.Minutes} dk" : $"{t.Minutes} dk {t.Seconds} sn";

    public static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0.0} MB" : $"{b / 1024.0:0} KB";
}
