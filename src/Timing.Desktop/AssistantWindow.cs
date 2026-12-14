using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.App.Assistant;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 26: YBT Asistan paneli — bağımsız, boyutlandırılabilir, simge durumuna küçültülebilir pencere (ana ekran kullanılmaya
/// devam eder; reader okumaları durmaz). Başlıkta aktif yarışın adı; sohbet geçmişi; komut kutusu + Gönder; değişiklik isteğinde
/// önizleme ("Onayla ve Uygula" / "İptal") ve "Geri Al". Komutlar arka planda işlenir (arayüz donmaz). Veri dışarı gönderilmez.
/// </summary>
public sealed class AssistantWindow : OpsWindow
{
    private readonly StackPanel _history = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBox _input = new() { MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 4, 8, 4), AcceptsReturn = false };
    private readonly Button _send = new() { Content = "Gönder", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _undo = new() { Content = "Geri Al", MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Asistanın son uyguladığı işlemi geri alır." };
    private readonly Border _previewBox = new() { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(1) };
    private readonly TextBlock _previewTitle = new() { FontWeight = FontWeights.SemiBold, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _previewText = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas") };
    private readonly Button _apply = new() { Content = "Onayla ve Uygula", MinWidth = 140 };
    private readonly Button _cancel = new() { Content = "İptal", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
    private AssistantPreview? _preview;
    private bool _busy;

    public AssistantWindow(MainWindow main) : base(main, "YBT Asistan", 620, 720, TimeSpan.FromSeconds(1))
    {
        MinWidth = 420;
        _scroll = new ScrollViewer { Content = _history, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _previewBox.Background = Theme.Brush("PanelBrush");
        _previewBox.BorderBrush = Theme.Brush("AccentBrush");
        _input.Background = Theme.Brush("InputBrush");
        _input.Foreground = Theme.Brush("TextBrush");
        _input.CaretBrush = Theme.Brush("TextBrush");
        _input.BorderBrush = Theme.Brush("BorderBrush");
        _previewText.Foreground = Theme.Brush("TextBrush");
        _apply.Background = Theme.Brush("AccentBrush");
        _apply.Foreground = Brushes.Black;
        _apply.FontWeight = FontWeights.SemiBold;

        var previewButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        previewButtons.Children.Add(_apply);
        previewButtons.Children.Add(_cancel);
        var previewPanel = new StackPanel();
        previewPanel.Children.Add(_previewTitle);
        previewPanel.Children.Add(_previewText);
        previewPanel.Children.Add(previewButtons);
        _previewBox.Child = previewPanel;

        var inputRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_undo, Dock.Right);
        DockPanel.SetDock(_send, Dock.Right);
        inputRow.Children.Add(_undo);
        inputRow.Children.Add(_send);
        inputRow.Children.Add(_input);

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Children.Add(new Border { BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), Background = Theme.Brush("InputBrush"), Padding = new Thickness(8), Child = _scroll });
        Grid.SetRow(_previewBox, 1);
        body.Children.Add(_previewBox);
        Grid.SetRow(inputRow, 2);
        body.Children.Add(inputRow);
        SetLayout("", null, body);

        _send.Click += async (_, _) => await SendAsync();
        _input.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await SendAsync();
            }
        };
        _apply.Click += async (_, _) => await ApplyAsync();
        _cancel.Click += (_, _) =>
        {
            if (_preview is { CanApply: true }) Run(a => a.Cancel());
            else ShowPreview(null);
        };
        _undo.Click += (_, _) => UndoWithConfirm("Son yaptığın işlemi geri al");
        Loaded += (_, _) => _input.Focus();
    }

    /// <summary>Tanılama / test: komutu yazıp gönderir.</summary>
    internal Task SubmitAsync(string text)
    {
        _input.Text = text;
        return SendAsync();
    }

    internal AssistantPreview? CurrentPreview => _preview;

    internal Task ConfirmAsync() => ApplyAsync();

    internal int MessageCount => _history.Children.Count;

    protected override void OnBind(EventRuntime rt)
    {
        _history.Children.Clear();
        ShowPreview(null);
        foreach (var m in rt.Assistant.History(200)) AddBubble(m.Role == 0, m.Text, m.CreatedUtc.ToLocalTime());
        if (_history.Children.Count == 0)
        {
            AddBubble(false, "Merhaba. Aktif yarışın verileriyle çalışırım; veriler bilgisayardan dışarı gönderilmez. " +
                             "Değişiklik gerektiren işlemler önce önizlenir, onayınızla uygulanır ve geri alınabilir.\n\n" + YbtAssistant.HelpText, DateTime.Now);
        }
        rt.Assistant.Notice += OnNotice;
    }

    protected override void OnUnbind(EventRuntime rt)
    {
        rt.Assistant.Notice -= OnNotice;
        _history.Children.Clear();
        ShowPreview(null);
    }

    private void OnNotice(string text) => Dispatcher.BeginInvoke(() => AddBubble(false, text, DateTime.Now));

    protected override void OnTick()
    {
        bool open = Rt is not null;
        _send.IsEnabled = open && !_busy;
        _input.IsEnabled = open;
        _undo.IsEnabled = open && !_busy;
        _apply.IsEnabled = !_busy && _preview is { CanApply: true };
        StatusText.Text = Rt is null ? "Yarış açık değil."
            : _busy ? "İşleniyor… (ana ekran ve reader okumaları çalışmaya devam eder)"
            : "Yerel komut motoru (internet / yapay zekâ servisi gerekmez). Tahmini geçişler resmi süre değildir.";
    }

    private async Task SendAsync()
    {
        string text = _input.Text.Trim();
        if (text.Length == 0 || Rt is not { } rt || _busy) return;
        _input.Clear();
        // Revizyon 80: "geri al" komutu da doğrudan geri almaz; ortak onay penceresinden geçer.
        if (AssistantParser.Parse(text, rt.Engine.Points, rt.Engine.Races).Intent == AssistantIntent.Undo)
        {
            UndoWithConfirm(text);
            return;
        }
        await RunAsync(a => a.Ask(text), text);
    }

    /// <summary>
    /// Revizyon 80: asistanın son işlemini (manuel derece / düzeltme / tahmin) onay penceresiyle geri alır. Vazgeç / ESC → hiçbir şey yazılmaz.
    /// Sohbet geçmişine istek ve sonuç yazılır.
    /// </summary>
    private void UndoWithConfirm(string userText)
    {
        if (Rt is not { } rt || _busy) return;
        AddBubble(true, userText, DateTime.Now);
        string reply;
        try
        {
            var op = rt.Db.GetAssistantOperations().LastOrDefault(o => !o.Undone);
            var res = op is null ? null : UndoConfirm.Run(this, rt, () => rt.PreviewPassUndo(op.Id), "Geri alınacak asistan işlemi yok.");
            reply = res?.Message ?? "Geri alınacak asistan işlemi yok.";
            rt.Db.AddAssistantMessage(0, userText);
            rt.Db.AddAssistantMessage(1, reply, res is { Done: true } ? op!.Id : null);
        }
        catch (Exception ex)
        {
            rt.LogError("Asistan geri alma işlemi başarısız", ex);
            reply = "Geri alma yapılamadı; hiçbir veri değiştirilmedi. Ayrıntı günlüğe yazıldı: " + ex.Message;
        }
        Show(new AssistantReply(reply));
    }

    private async Task ApplyAsync()
    {
        if (_preview is not { CanApply: true } p || _busy) return;
        await RunAsync(a => a.Confirm(p.Id), null);
    }

    private void Run(Func<YbtAssistant, AssistantReply> action)
    {
        if (Rt is not { } rt) return;
        var reply = action(rt.Assistant);
        Show(reply);
    }

    private async Task RunAsync(Func<YbtAssistant, AssistantReply> action, string? userText)
    {
        if (Rt is not { } rt) return;
        if (userText is not null) AddBubble(true, userText, DateTime.Now);
        _busy = true;
        OnTick();
        try
        {
            var reply = await Task.Run(() => action(rt.Assistant));
            Show(reply);
        }
        catch (Exception ex)
        {
            rt.LogError("Asistan işlemi başarısız", ex);
            AddBubble(false, "İşlem tamamlanamadı; hiçbir veri değiştirilmedi. Ayrıntı günlüğe yazıldı: " + ex.Message, DateTime.Now);
        }
        finally
        {
            _busy = false;
            OnTick();
        }
    }

    /// <summary>Son asistan yanıtı (tanılama).</summary>
    internal string LastReplyText { get; private set; } = "";

    private void Show(AssistantReply reply)
    {
        LastReplyText = reply.Text;
        AddBubble(false, reply.Text, DateTime.Now);
        ShowPreview(reply.Preview);
    }

    private void ShowPreview(AssistantPreview? p)
    {
        _preview = p;
        _previewBox.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        if (p is null) return;
        _previewTitle.Text = "Önizleme — " + p.Title;
        _previewText.Text = p.Details;
        _apply.Visibility = p.CanApply ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Content = p.CanApply ? "İptal" : "Kapat";
    }

    private void AddBubble(bool user, string text, DateTime at)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Theme.Brush("TextBrush"), Padding = new Thickness(0),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = (user ? "Siz" : "YBT Asistan") + "  ·  " + at.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            FontSize = 10.5, Foreground = user ? Theme.Brush("AccentBrush") : Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 3),
        });
        stack.Children.Add(box);
        _history.Children.Add(new Border
        {
            Background = user ? Theme.Brush("AccentDimBrush") : Theme.Brush("PanelBrush"),
            BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(user ? 0 : 1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 8), Margin = user ? new Thickness(60, 4, 0, 4) : new Thickness(0, 4, 40, 4), Child = stack,
        });
        if (_history.Children.Count > 400) _history.Children.RemoveAt(0);
        _scroll.ScrollToEnd();
    }
}
