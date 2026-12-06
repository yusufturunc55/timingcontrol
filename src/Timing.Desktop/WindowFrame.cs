using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 47: bütün YBT pencereleri için ortak özel pencere çerçevesi. Windows'un beyaz başlık çubuğu yerine temaya uygun başlık çubuğu:
/// solda program simgesi ve başlık, sağda Simge Durumuna Küçült / Ekranı Kapla–Önceki Boyut / Kapat (boyutlandırılamayan küçük pencerelerde
/// yalnızca Kapat). <see cref="WindowChrome"/> kullanılır: sürükleme, çift tıkla büyütme, kenardan boyutlandırma, Aero Snap, çoklu monitör,
/// görev çubuğu, Alt+F4, sistem menüsü ve DPI ölçekleme Windows'un kendi davranışıdır. Tam ekran (WindowStyle None) modunda başlık çubuğu gizlenir.
/// Pencerenin içeriği, düğmeleri ve davranışı değişmez; yalnızca dış çerçeve. Açılışta pencere çalışma alanına sığdırılır (<see cref="ScreenFit"/>).
/// </summary>
public static class WindowFrame
{
    public const double TitleHeight = 34;

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("FrameState", typeof(FrameState), typeof(WindowFrame));

    private sealed class FrameState
    {
        public required WindowChrome Chrome { get; init; }
        public required Border Root { get; init; }
        public required Border TitleBar { get; init; }
        public required TextBlock TitleText { get; init; }
        public required Button Min { get; init; }
        public required Button Max { get; init; }
        public required Button Close { get; init; }
        public EventHandler? StyleChanged { get; set; }
        public EventHandler? ResizeChanged { get; set; }
        public EventHandler? BackgroundChanged { get; set; }
    }

    private static readonly Lazy<ControlTemplate> Template = new(() => (ControlTemplate)XamlReader.Parse(TemplateXaml));

    /// <summary>Çerçevenin uygulandığı pencere mi (tanılama).</summary>
    public static bool IsApplied(Window w) => w.GetValue(StateProperty) is FrameState;

    /// <summary>
    /// Çerçeveyi uygular (birden çok çağrı zararsız). Pencere taban sınıflarının kurucularının sonunda çağrılır (ilk gösterimde Windows başlığı
    /// görünmesin); başka her pencere için <see cref="Register"/> yüklenme anında uygular.
    /// </summary>
    public static void Apply(Window w)
    {
        if (IsApplied(w)) return;
        var chrome = new WindowChrome
        {
            CaptionHeight = TitleHeight, GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false, NonClientFrameEdges = NonClientFrameEdges.None, ResizeBorderThickness = ResizeBorder(w),
        };
        WindowChrome.SetWindowChrome(w, chrome);
        w.Template = Template.Value;
        w.ApplyTemplate();
        T Part<T>(string name) where T : class => w.Template.FindName(name, w) as T ?? throw new InvalidOperationException("Pencere şablonu parçası yok: " + name);
        var state = new FrameState
        {
            Chrome = chrome, Root = Part<Border>("PART_Root"), TitleBar = Part<Border>("PART_TitleBar"), TitleText = Part<TextBlock>("PART_Title"),
            Min = Part<Button>("PART_Min"), Max = Part<Button>("PART_Max"), Close = Part<Button>("PART_Close"),
        };
        w.SetValue(StateProperty, state);
        state.Min.Click += (_, _) => SystemCommands.MinimizeWindow(w);
        state.Max.Click += (_, _) => ToggleMaximize(w);
        state.Close.Click += (_, _) => w.Close();
        w.StateChanged += (_, _) => Update(w);
        w.SizeChanged += (_, _) => { if (w.WindowState == WindowState.Maximized) Update(w); };
        w.Loaded += (_, _) => { Colorize(w); Update(w); FitOnScreen(w); };
        state.StyleChanged = (_, _) => Update(w);
        state.ResizeChanged = (_, _) => { chrome.ResizeBorderThickness = ResizeBorder(w); Update(w); };
        state.BackgroundChanged = (_, _) => Colorize(w);
        Descriptor(Window.WindowStyleProperty).AddValueChanged(w, state.StyleChanged);
        Descriptor(Window.ResizeModeProperty).AddValueChanged(w, state.ResizeChanged);
        Descriptor(Control.BackgroundProperty).AddValueChanged(w, state.BackgroundChanged);
        w.Closed += (_, _) =>
        {
            Descriptor(Window.WindowStyleProperty).RemoveValueChanged(w, state.StyleChanged);
            Descriptor(Window.ResizeModeProperty).RemoveValueChanged(w, state.ResizeChanged);
            Descriptor(Control.BackgroundProperty).RemoveValueChanged(w, state.BackgroundChanged);
        };
        Colorize(w);
        Update(w);
    }

    /// <summary>Uygulama açılışında bir kez: taban sınıflardan türemeyen her pencereye yüklenirken çerçeveyi uygular.</summary>
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window w && !IsApplied(w)) Apply(w);
        }));

    public static void ToggleMaximize(Window w)
    {
        if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w);
        else if (w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip) SystemCommands.MaximizeWindow(w);
    }

    private static DependencyPropertyDescriptor Descriptor(DependencyProperty p) => DependencyPropertyDescriptor.FromProperty(p, typeof(Window));

    private static bool Resizable(Window w) => w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;

    private static Thickness ResizeBorder(Window w) => Resizable(w) ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);

    /// <summary>Düğme görünürlüğü, büyüt / önceki boyut simgesi, tam ekranda başlığın gizlenmesi ve ekranı kaplarken taşma payı.</summary>
    private static void Update(Window w)
    {
        if (w.GetValue(StateProperty) is not FrameState s) return;
        bool full = w.WindowStyle == WindowStyle.None;
        bool max = w.WindowState == WindowState.Maximized;
        s.TitleBar.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        s.Min.Visibility = w.ResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;
        s.Max.Visibility = Resizable(w) ? Visibility.Visible : Visibility.Collapsed;
        s.Max.Content = max ? "" : "";
        s.Max.ToolTip = max ? "Önceki Boyut" : "Ekranı Kapla";
        var pad = !full && max ? MaximizedPadding(w) : new Thickness(0);
        s.Root.Padding = pad;
        s.Root.BorderThickness = full || max ? new Thickness(0) : new Thickness(1);
        s.Chrome.CaptionHeight = full ? 0 : TitleHeight + pad.Top;
    }

    /// <summary>Başlık metni / düğme renkleri pencerenin zemin rengine göre (açık / koyu); temaya ya da pencereye özel sabit yok.</summary>
    private static void Colorize(Window w)
    {
        if (w.GetValue(StateProperty) is not FrameState s) return;
        bool dark = w.Background is SolidColorBrush b ? Luminance(b.Color) < 0.5 : !Theme.IsLight;
        var fore = new SolidColorBrush(dark ? Color.FromRgb(0xF1, 0xF3, 0xF5) : Color.FromRgb(0x1B, 0x1D, 0x21));
        var hover = new SolidColorBrush(dark ? Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
        var line = new SolidColorBrush(dark ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x00, 0x00, 0x00));
        fore.Freeze();
        hover.Freeze();
        line.Freeze();
        s.TitleText.Foreground = fore;
        s.TitleBar.BorderBrush = line;
        s.Root.BorderBrush = line;
        foreach (var button in new[] { s.Min, s.Max })
        {
            button.Foreground = fore;
            button.Tag = hover;
        }
        s.Close.Foreground = fore;
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    // ---------------------------------------------------------------- ekran hesapları (Win32; yalnızca okur)

    private static ScreenRect? WorkAreaDip(Window w, out ScreenRect windowDip)
    {
        windowDip = default;
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero || PresentationSource.FromVisual(w)?.CompositionTarget is not { } target) return null;
        if (!GetWindowRect(hwnd, out var r)) return null;
        var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return null;
        var m = target.TransformFromDevice;
        ScreenRect Dip(NativeRect x) => new(x.Left * m.M11, x.Top * m.M22, (x.Right - x.Left) * m.M11, (x.Bottom - x.Top) * m.M22);
        windowDip = Dip(r);
        return Dip(info.Work);
    }

    private static Thickness MaximizedPadding(Window w)
    {
        if (WorkAreaDip(w, out var win) is not { } work) return new Thickness(0);
        var (l, t, r, b) = ScreenFit.MaximizedOverflow(win, work);
        return new Thickness(l, t, r, b);
    }

    /// <summary>Açılışta normal boyuttaki pencere çalışma alanına sığdırılır (ekran dışına taşmaz, görev çubuğunu örtmez).</summary>
    private static void FitOnScreen(Window w)
    {
        if (w.WindowState != WindowState.Normal || w.WindowStyle == WindowStyle.None || WorkAreaDip(w, out var win) is not { } work) return;
        var fit = ScreenFit.Fit(new ScreenRect(w.Left, w.Top, w.ActualWidth, w.ActualHeight), [work], w.MinWidth, w.MinHeight);
        _ = win;
        if (Math.Abs(fit.Width - w.ActualWidth) > 1) w.Width = fit.Width;
        if (Math.Abs(fit.Height - w.ActualHeight) > 1) w.Height = fit.Height;
        if (Math.Abs(fit.Left - w.Left) > 1) w.Left = fit.Left;
        if (Math.Abs(fit.Top - w.Top) > 1) w.Top = fit.Top;
    }

    /// <summary>Tanılama: pencerenin başlık çubuğu düğmeleri (görünenler) ve başlık metni.</summary>
    internal static (bool TitleVisible, string Title, IReadOnlyList<string> Buttons, Thickness Padding) Describe(Window w)
    {
        if (w.GetValue(StateProperty) is not FrameState s) return (false, "", [], new Thickness());
        var buttons = new[] { (s.Min, "Küçült"), (s.Max, w.WindowState == WindowState.Maximized ? "Önceki Boyut" : "Ekranı Kapla"), (s.Close, "Kapat") }
            .Where(x => x.Item1.Visibility == Visibility.Visible).Select(x => x.Item2).ToList();
        return (s.TitleBar.Visibility == Visibility.Visible, s.TitleText.Text, buttons, s.Root.Padding);
    }

    /// <summary>Tanılama: başlık çubuğu düğmesine tıklama (Küçült / Ekranı Kapla / Kapat).</summary>
    internal static void Click(Window w, string which)
    {
        if (w.GetValue(StateProperty) is not FrameState s) return;
        var button = which switch { "Küçült" => s.Min, "Kapat" => s.Close, _ => s.Max };
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));
    }

    /// <summary>Tanılama: pencere ve bulunduğu monitörün çalışma alanı (DIP).</summary>
    internal static (ScreenRect Window, ScreenRect Work)? Bounds(Window w) => WorkAreaDip(w, out var win) is { } work ? (win, work) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor; public NativeRect Work; public uint Flags; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    // ---------------------------------------------------------------- ortak şablon

    private const string TemplateXaml = """
        <ControlTemplate TargetType="Window"
                         xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:shell="clr-namespace:System.Windows.Shell;assembly=PresentationFramework">
          <ControlTemplate.Resources>
            <Style x:Key="CaptionButton" TargetType="Button">
              <Setter Property="Width" Value="46"/>
              <Setter Property="Focusable" Value="False"/>
              <Setter Property="FontFamily" Value="Segoe MDL2 Assets"/>
              <Setter Property="FontSize" Value="10"/>
              <Setter Property="shell:WindowChrome.IsHitTestVisibleInChrome" Value="True"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="Button">
                    <Border Name="Bd" Background="Transparent">
                      <TextBlock Name="Glyph" Text="{TemplateBinding Content}" Foreground="{TemplateBinding Foreground}"
                                 HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Bd" Property="Background" Value="{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}"/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
          </ControlTemplate.Resources>
          <Border Name="PART_Root" Background="{TemplateBinding Background}" BorderThickness="1">
            <DockPanel>
              <Border Name="PART_TitleBar" DockPanel.Dock="Top" Height="34" BorderThickness="0,0,0,1" Background="{TemplateBinding Background}">
                <DockPanel>
                  <StackPanel DockPanel.Dock="Right" Orientation="Horizontal">
                    <Button Name="PART_Min" Style="{StaticResource CaptionButton}" Content="&#xE921;" ToolTip="Simge Durumuna Küçült"/>
                    <Button Name="PART_Max" Style="{StaticResource CaptionButton}" Content="&#xE922;" ToolTip="Ekranı Kapla"/>
                    <Button Name="PART_Close" Style="{StaticResource CaptionButton}" Content="&#xE8BB;" ToolTip="Kapat">
                      <Button.Template>
                        <ControlTemplate TargetType="Button">
                          <Border Name="Bd" Background="Transparent">
                            <TextBlock Name="Glyph" Text="{TemplateBinding Content}" Foreground="{TemplateBinding Foreground}"
                                       HorizontalAlignment="Center" VerticalAlignment="Center"/>
                          </Border>
                          <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                              <Setter TargetName="Bd" Property="Background" Value="#E81123"/>
                              <Setter TargetName="Glyph" Property="Foreground" Value="White"/>
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                              <Setter TargetName="Bd" Property="Background" Value="#F1707A"/>
                            </Trigger>
                          </ControlTemplate.Triggers>
                        </ControlTemplate>
                      </Button.Template>
                    </Button>
                  </StackPanel>
                  <Image Source="{TemplateBinding Icon}" Width="16" Height="16" Margin="10,0,8,0" VerticalAlignment="Center"
                         RenderOptions.BitmapScalingMode="HighQuality"/>
                  <TextBlock Name="PART_Title" Text="{TemplateBinding Title}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"
                             FontFamily="Segoe UI Variable Text, Segoe UI" FontSize="12.5"/>
                </DockPanel>
              </Border>
              <AdornerDecorator>
                <ContentPresenter/>
              </AdornerDecorator>
            </DockPanel>
          </Border>
        </ControlTemplate>
        """;
}
