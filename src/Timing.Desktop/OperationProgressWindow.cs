using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Timing.Desktop;

/// <summary>
/// Uzun süren veri işlemleri (Excel okuma, eşleştirme, kaydetme, dışa aktarma) için ilerleme penceresi.
///  • İş ARKA PLANDA (Task.Run) çalışır; arayüz iş parçacığı hiçbir zaman beklemez, pencere donmaz.
///  • İlerleme yüzdesi Progress&lt;int&gt; ile arayüze güvenli biçimde (Dispatcher üzerinden) aktarılır.
///  • Pencere kalıcıdır (modal): işlem sürerken aynı işlem ikinci kez başlatılamaz (çift tıklama önlenir).
///  • "İptal" CancellationToken ile işi durdurur; pencere ancak iş gerçekten bittiğinde kapanır.
///  • İşin hatası ya da iptali çağırana aynen iletilir (OperationCanceledException / özgün istisna).
/// </summary>
public sealed class OperationProgressWindow : Window
{
    private readonly ProgressBar _bar = new() { Height = 16, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 10, 0, 4) };
    private readonly TextBlock _percent = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
    private readonly Button _cancel;
    private readonly CancellationTokenSource _cts = new();
    private bool _finished;

    /// <summary>Yalnızca tanılama: şu an açık olan ilerleme penceresi.</summary>
    internal static OperationProgressWindow? Active { get; private set; }

    /// <summary>Yalnızca tanılama: bildirilen en son yüzde.</summary>
    internal int LastPercent { get; private set; }

    private OperationProgressWindow(Window owner, string title, string message, string? cancelNote)
    {
        Title = title;
        Owner = owner;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.Resources["PanelBrush"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        WindowFrame.Apply(this); // Revizyon 47: ortak özel başlık çubuğu
        _note.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
        _message.Text = message;
        _percent.Text = "%0";

        _cancel = new Button { Content = "İptal", MinWidth = 92, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        _cancel.Click += (_, _) => RequestCancel();
        if (cancelNote is not null)
        {
            // İptal edilemeyen aşama (ör. tek veritabanı işlemi): düğme görünür ama kapalıdır, nedeni yazılır.
            _cancel.IsEnabled = false;
            _note.Text = cancelNote;
        }

        var top = new DockPanel();
        DockPanel.SetDock(_percent, Dock.Right);
        top.Children.Add(_percent);
        top.Children.Add(_message);
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(_cancel, Dock.Right);
        bottom.Children.Add(_cancel);
        bottom.Children.Add(_note);
        var body = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        body.Children.Add(top);
        body.Children.Add(_bar);
        body.Children.Add(bottom);
        Content = body;

        Loaded += (_, _) =>
        {
            if (_finished) Close();
        };
    }

    private void SetPercent(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (value < LastPercent) return; // aşamalar arasında geri gitmez
        LastPercent = value;
        _bar.Value = value;
        _percent.Text = "%" + value;
    }

    private void RequestCancel()
    {
        if (_finished || _cts.IsCancellationRequested || !_cancel.IsEnabled) return;
        _cts.Cancel();
        _cancel.IsEnabled = false;
        _message.Text = "İptal ediliyor… (yarım kalan iş geri alınıyor)";
    }

    /// <summary>Yalnızca tanılama: kullanıcının "İptal"e basmasıyla aynı.</summary>
    internal void CancelForDiagnostics() => RequestCancel();

    private void Finish()
    {
        _finished = true;
        if (IsLoaded) Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Pencere iş bitmeden kapatılamaz: kapat (X) düğmesi iptal isteği sayılır.
        if (!_finished)
        {
            e.Cancel = true;
            RequestCancel();
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (ReferenceEquals(Active, this)) Active = null;
        _cts.Dispose();
        base.OnClosed(e);
    }

    /// <summary>
    /// <paramref name="work"/> işini arka planda çalıştırır, bitene kadar ilerleme penceresini gösterir ve sonucu döner.
    /// Arayüz iş parçacığından çağrılmalıdır. İptal edilirse <see cref="OperationCanceledException"/> fırlatılır.
    /// </summary>
    /// <param name="cancelNote">null değilse işlem iptal edilemez ve bu açıklama gösterilir.</param>
    public static async Task<T> RunAsync<T>(Window owner, string title, string message, Func<IProgress<int>, CancellationToken, T> work, string? cancelNote = null)
    {
        var window = new OperationProgressWindow(owner, title, message, cancelNote);
        var progress = new Progress<int>(window.SetPercent); // arayüz iş parçacığında oluşturuldu: bildirimler arayüze aktarılır
        var token = window._cts.Token;
        var task = Task.Run(() => work(progress, token));
        _ = task.ContinueWith(_ => window.Dispatcher.BeginInvoke(window.Finish, System.Windows.Threading.DispatcherPriority.Background),
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        Active = window;
        window.ShowDialog(); // iç mesaj döngüsü: arayüz yanıt vermeye devam eder
        return await task.ConfigureAwait(true);
    }

    public static Task RunAsync(Window owner, string title, string message, Action<IProgress<int>, CancellationToken> work, string? cancelNote = null) =>
        RunAsync(owner, title, message, (p, ct) =>
        {
            work(p, ct);
            return true;
        }, cancelNote);
}
