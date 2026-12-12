using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>Koyu temalı, kodla kurulan basit form penceresi (etiket + alan satırları, Tamam / Vazgeç).</summary>
public class FormDialog : Window
{
    private readonly StackPanel _body = new() { Margin = new Thickness(18, 16, 18, 8) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 8, 18, 16) };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0, 18, 0), Visibility = Visibility.Collapsed };

    /// <summary>Tamam'a basılınca çağrılır; hata metni dönerse pencere kapanmaz ve metin gösterilir.</summary>
    public Func<string?>? Validate { get; set; }

    public FormDialog(string title, Window? owner, double width = 440, string? okText = null, bool showCancel = true)
    {
        Title = title;
        Owner = owner;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.Resources["PanelBrush"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        _error.Foreground = (Brush)Application.Current.Resources["RedBrush"];

        var ok = new Button { Content = okText ?? Loc.T("Dlg.Ok"), IsDefault = true, MinWidth = 92, Style = (Style)Application.Current.Resources["PrimaryButton"] };
        ok.Click += (_, _) =>
        {
            string? problem;
            try
            {
                problem = Validate?.Invoke();
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            if (problem is null)
            {
                DialogResult = true;
                return;
            }
            _error.Text = problem;
            _error.Visibility = Visibility.Visible;
        };
        _buttons.Children.Add(ok);
        if (showCancel)
        {
            _buttons.Children.Add(new Button { Content = Loc.T("Dlg.Cancel"), IsCancel = true, MinWidth = 92, Margin = new Thickness(8, 0, 0, 0) });
        }

        var root = new StackPanel();
        root.Children.Add(_body);
        root.Children.Add(_error);
        root.Children.Add(_buttons);
        Content = root;
    }

    private void AddLabel(string label) =>
        _body.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["Small"], Margin = new Thickness(0, _body.Children.Count == 0 ? 0 : 10, 0, 4) });

    public TextBox AddText(string label, string value, bool enabled = true)
    {
        AddLabel(label);
        var box = new TextBox { Text = value, IsEnabled = enabled };
        _body.Children.Add(box);
        if (_body.Children.Count == 2) Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return box;
    }

    public ComboBox AddCombo(string label, IEnumerable<(string Text, object? Value)> items, object? selected)
    {
        AddLabel(label);
        var combo = new ComboBox { DisplayMemberPath = "Key", SelectedValuePath = "Value" };
        foreach (var (text, value) in items) combo.Items.Add(new KeyValuePair<string, object?>(text, value));
        combo.SelectedValue = selected;
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
        _body.Children.Add(combo);
        return combo;
    }

    /// <summary>Yan yana birden çok alan (etiket + denetim) ekler.</summary>
    public FrameworkElement AddRow(params (string Label, FrameworkElement Control)[] cells)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-5, _body.Children.Count == 0 ? 0 : 10, -5, 0) };
        foreach (var (label, control) in cells)
        {
            var cell = new StackPanel { Margin = new Thickness(5, 0, 5, 0) };
            cell.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["Small"], Margin = new Thickness(0, 0, 0, 4) });
            cell.Children.Add(control);
            grid.Children.Add(cell);
        }
        _body.Children.Add(grid);
        return grid;
    }

    public static ComboBox NewCombo(IEnumerable<(string Text, object? Value)> items, object? selected)
    {
        var combo = new ComboBox { DisplayMemberPath = "Key", SelectedValuePath = "Value" };
        foreach (var (text, value) in items) combo.Items.Add(new KeyValuePair<string, object?>(text, value));
        combo.SelectedValue = selected;
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
        return combo;
    }

    public CheckBox AddCheck(string label, bool value)
    {
        var check = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 12, 0, 0) };
        _body.Children.Add(check);
        return check;
    }

    public TextBlock AddNote(string text)
    {
        var note = new TextBlock { Text = text, Style = (Style)Application.Current.Resources["Small"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        _body.Children.Add(note);
        return note;
    }

    public T AddElement<T>(T element) where T : UIElement
    {
        _body.Children.Add(element);
        return element;
    }

    /// <summary>
    /// Revizyon 74: pencereyi yeniden boyutlandırılabilir yapar; içerik kaydırılabilir, Tamam / Vazgeç her zaman görünür. Yükseklik ekrana sığar.
    /// </summary>
    public void MakeResizable(double minWidth, double minHeight = 360)
    {
        if (Content is not StackPanel root) return;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = minWidth;
        MinHeight = minHeight;
        MaxHeight = SystemParameters.WorkArea.Height;
        root.Children.Clear();
        var dock = new DockPanel();
        DockPanel.SetDock(_buttons, Dock.Bottom);
        DockPanel.SetDock(_error, Dock.Bottom);
        dock.Children.Add(_buttons);
        dock.Children.Add(_error);
        dock.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = dock;
    }

    public Button AddExtraButton(string text, Action onClick)
    {
        var button = new Button { Content = text, MinWidth = 92, Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => onClick();
        _buttons.Children.Insert(0, button);
        return button;
    }

    /// <summary>Koyu temaya uyan salt okunur tablo üretir.</summary>
    public static DataGrid MakeGrid(System.Collections.IEnumerable items, params (string Header, string Path, double Width, bool Mono)[] columns)
    {
        var grid = new DataGrid { ItemsSource = items, MaxHeight = 320, CanUserSortColumns = true };
        foreach (var (header, path, width, mono) in columns)
        {
            var column = new DataGridTextColumn
            {
                Header = header, Binding = new Binding(path) { Mode = BindingMode.OneWay },
                Width = double.IsNaN(width) ? new DataGridLength(1, DataGridLengthUnitType.Star) : width,
            };
            if (mono) column.FontFamily = new FontFamily("Consolas");
            grid.Columns.Add(column);
        }
        return grid;
    }

    public static bool Confirm(Window owner, string message) =>
        MessageBox.Show(owner, message, Loc.T("Dlg.Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public static void Error(Window owner, string message) =>
        MessageBox.Show(owner, message, Loc.T("Dlg.Error"), MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void Info(Window owner, string title, string message) =>
        MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
}
