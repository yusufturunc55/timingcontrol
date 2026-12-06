using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>Revizyon 26: sağ altta turuncu YBT Asistan düğmesi; paneli bağımsız pencere olarak açar (ana ekran kullanılmaya devam eder).</summary>
public partial class MainWindow
{
    internal const string AssistantKey = "assistant";

    private Button? _assistantButton;

    private void InitAssistantButton()
    {
        var glyph = new TextBlock
        {
            Text = "\uE8BD", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 22, Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var circle = new FrameworkElementFactory(typeof(Border));
        circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(26));
        circle.SetValue(Border.BackgroundProperty, Theme.Brush("AccentBrush"));
        circle.SetValue(Border.BorderBrushProperty, Theme.Brush("SelectedBrush"));
        circle.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        circle.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        _assistantButton = new Button
        {
            Content = glyph, Width = 52, Height = 52, Cursor = System.Windows.Input.Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 28, 18),
            ToolTip = "YBT Asistan — yarış verileri hakkında soru sorun, eksik geçişleri bulun (yerel çalışır, veri dışarı gönderilmez)",
            Template = new ControlTemplate(typeof(Button)) { VisualTree = circle },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 },
        };
        AutomationPropertiesHelper(_assistantButton);
        _assistantButton.Click += (_, _) => ShowAssistant();
        Grid.SetRow(_assistantButton, Root.RowDefinitions.Count - 2);
        Panel.SetZIndex(_assistantButton, 100);
        Root.Children.Add(_assistantButton);
    }

    private static void AutomationPropertiesHelper(Button b) => System.Windows.Automation.AutomationProperties.SetName(b, "YBT Asistan");

    /// <summary>YBT Asistan panelini açar (açıksa öne getirir).</summary>
    internal AssistantWindow ShowAssistant() => OpsWindows.ShowSingle(AssistantKey, () => new AssistantWindow(this));
}
