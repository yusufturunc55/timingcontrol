using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 73: yarışı sunucuya gönderme — aşamalar, sorunlar (hangi mesafe / kontrol noktası / cihaz) ve GERÇEK sonuç: görev atanan bilgisayar sayısı ve
/// görevi aldığını onaylayan (YBT Agent) bilgisayar sayısı. Onaylar pencere açıkken yenilenir.
/// </summary>
public sealed class RaceSendWindow : Window
{
    private static string L(string tr, string en) => Loc.Instance.Language == "en" ? en : tr;

    private static readonly (string Tr, string En)[] StageNames =
    [
        ("Yarış yapılandırması denetleniyor", "Checking the race"), ("Sunucu, yetki ve cihazlar denetleniyor", "Checking server, permission and devices"),
        ("Yarış gönderiliyor, görevler dağıtılıyor", "Sending the race and tasks"), ("Saha bilgisayarlarının onayı", "Field computer confirmations"),
    ];

    private readonly MainViewModel _vm;
    private readonly ProgressBar _progress = new() { Height = 6, Minimum = 0, Maximum = 4, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _stage = new() { FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _result = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Tag = "send:result" };
    private readonly StackPanel _list = new() { Tag = "send:list" };
    private readonly Button _again;
    private readonly DispatcherTimer _timer;
    private bool _sent;
    private string _head = "";

    public RaceSendWindow(MainWindow main, MainViewModel vm)
    {
        _vm = vm;
        Owner = main;
        Title = L("Yarışı Sunucuya Gönder", "Send Race to Server");
        Width = 620;
        Height = 440;
        MinWidth = 460;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Theme.Brush("BgBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;

        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = vm.EventName, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        top.Children.Add(_progress);
        top.Children.Add(_stage);
        top.Children.Add(_result);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        _again = new Button { Content = L("Yeniden Gönder", "Send again"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), Tag = "send:again" };
        _again.Click += (_, _) => Start();
        var ready = new Button { Content = L("Yarış Hazırlığı", "Race Readiness"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        ready.Click += (_, _) => OpsWindows.ShowReadiness(main);
        var close = new Button { Content = L("Kapat", "Close"), Padding = new Thickness(14, 5, 14, 5), IsCancel = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(_again);
        buttons.Children.Add(ready);
        buttons.Children.Add(close);
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Margin = new Thickness(0, 12, 0, 0) });
        Content = root;
        WindowFrame.Apply(this);

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, async (_, _) => await TickAsync(), Dispatcher) { IsEnabled = false };
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Tanılama: tarihi farklı sunucu kaydında sorulan soru (varsayılan ileti kutusu).</summary>
    internal Func<CentralExistingRace, string, bool?>? SameRaceQuestion { get; set; }

    internal string ResultText => _result.Text;

    internal IReadOnlyList<string> Lines => [.. _list.Children.OfType<FrameworkElement>().Select(x => x.Tag as string ?? "")];

    internal Task? Running { get; private set; }

    public void Start()
    {
        if (Running is { IsCompleted: false }) return;
        Running = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            _timer.Stop();
            _sent = false;
            _again.IsEnabled = false;
            _list.Children.Clear();
            _result.Text = "";
            var r = await _vm.SendRaceAsync(ShowStage, SameRaceQuestion ?? AskSameRace);
            _progress.Value = r.Ok ? 4 : 0;
            _stage.Text = "";
            _head = r.Message;
            _result.Text = r.Message;
            _result.Foreground = Theme.Brush(r.Ok ? "TextBrush" : "RedBrush");
            foreach (var p in r.Problems) AddLine(p.Where, p.Text, "AmberBrush");
            _sent = r.Ok;
            if (r.Ok && IsLoaded)
            {
                ShowTasks();
                _timer.Start();
            }
        }
        catch (Exception ex)
        {
            _vm.Log.Error("Yarış gönderme penceresi", ex);
            _result.Text = ex.Message;
            _result.Foreground = Theme.Brush("RedBrush");
        }
        finally
        {
            _again.IsEnabled = true;
        }
    }

    private void ShowStage(int stage)
    {
        _progress.Value = stage + 0.5;
        _stage.Text = L(StageNames[stage].Tr, StageNames[stage].En) + "…";
    }

    private bool? AskSameRace(CentralExistingRace old, string date) =>
        MessageBox.Show(this, $"Bu yarış sunucuda \"{old.Name}\" ({old.Date}) olarak kayıtlı; şimdiki tarihi {date}.\n\nEvet: aynı yarış, tarihi güncelle.\nHayır: ayrı bir yarış (yeni kayıt açılır, önceki değişmez).",
            Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    private async Task TickAsync()
    {
        try
        {
            if (!_sent || _vm.RaceSending) return;
            await _vm.RefreshRaceStatusAsync();
            ShowTasks();
        }
        catch (Exception ex)
        {
            _vm.Log.Error("Görev dağıtım durumu", ex);
        }
    }

    /// <summary>Yalnızca sunucunun bildirdiği gerçek durum; bilinmiyorsa açıkça yazılır.</summary>
    private void ShowTasks()
    {
        _list.Children.Clear();
        if (_vm.CentralRace is not { Ok: true } s)
        {
            _result.Text = _head + " " + L("Saha bilgisayarlarının durumu şu an alınamıyor.", "Field status is not available right now.");
            return;
        }
        _result.Text = _head + " " + MainViewModel.TaskSummary(s);
        foreach (var c in s.Computers)
        {
            var (text, brush) = TaskText(c.Task, c.Connection);
            AddLine(c.Name, text, brush);
        }
    }

    internal static (string Text, string Brush) TaskText(string task, string connection) => task switch
    {
        "received" => (L("Görev alındı", "Task received"), "InfoBrush"),
        "sent" when connection == "online" => (L("Görev iletildi, onay bekleniyor", "Task sent, waiting for confirmation"), "AmberBrush"),
        _ when connection == "unpaired" => (L("Bilgisayar eşleştirilmemiş; görev bekliyor", "Not paired; task waiting"), "AmberBrush"),
        _ when connection == "online" => (L("Görev iletiliyor", "Task on its way"), "AmberBrush"),
        _ => (L("Bilgisayar bağlı değil; açılınca görevi alacak", "Offline; will get the task when started"), "AmberBrush"),
    };

    private void AddLine(string head, string text, string brush)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
        t.Inlines.Add(new Run(head) { FontWeight = FontWeights.SemiBold });
        t.Inlines.Add(new Run("  —  " + text) { Foreground = Theme.Brush(brush) });
        _list.Children.Add(new Border { Child = t, Padding = new Thickness(0, 5, 0, 5), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Tag = head + " — " + text });
    }
}
