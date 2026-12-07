using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Reader;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 54: sonuç tablosunun üstünde "Reader Ekle" düğmesi ve canlı reader kartları (yatay, kaydırılabilir; fiziksel reader başına TEK kart —
/// ortak Start / Finish reader'ı birden çok mesafede kullanılsa da bir kart). Sol tık: Reader Dashboard; sağ tık: ortak menü (Bağlan / Bağlantıyı
/// Kes, Ayarlar, Reader'ı Temizle, Zamanı Eşitle, Sil) — aynı menü sağ paneldeki reader satırlarında da. Durum ışığı ortak kuraldan
/// (<see cref="EventRuntime.GetReaderLight"/>). Reader'a yalnızca TCP ile bağlanılır; doğrulanmamış cihaz komutu GÖNDERİLMEZ.
/// </summary>
public partial class MainWindow
{
    private readonly StackPanel _readerCards = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<int, ReaderCardView> _cardViews = [];
    private Button? _addReaderButton;
    private string _cardShape = "";
    private DispatcherTimer? _cardTimer;

    /// <summary>Tanılama: soru / bilgi pencerelerini göstermeden onaylanmış say.</summary>
    internal bool _skipReaderQuestions;

    private sealed class ReaderCardView
    {
        public required Border Card { get; init; }
        public required Ellipse Light { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Point { get; init; }
        public required TextBlock Info { get; init; }
    }

    private void InitReaderBar()
    {
        _addReaderButton = new Button
        {
            Content = "+ " + (En ? "Add Reader" : "Reader Ekle"), Style = (Style)FindResource("MiniButton"), Tag = "reader-add",
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(10, 4, 10, 4),
            ToolTip = En ? "Connect a reader to this main computer by IP address." : "Ana makineye Ethernet ile bağlı reader'ı IP adresiyle ekleyip bağlanır.",
        };
        _addReaderButton.Click += (_, _) => ShowAddReader();
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_addReaderButton, Dock.Left);
        dock.Children.Add(_addReaderButton);
        dock.Children.Add(new ScrollViewer
        {
            Content = _readerCards, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.HorizontalOnly,
        });
        ReaderBarHost.Content = dock;
        ReaderList.PreviewMouseRightButtonUp += ReaderList_RightClick;
        _cardTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => RefreshReaderCards(), Dispatcher);
        _cardTimer.Start();
    }

    /// <summary>Kartları günceller: reader kümesi değiştiyse yeniden kurar, yoksa yalnızca ışık / sayı / metinler.</summary>
    internal void RefreshReaderCards()
    {
        try
        {
            var rt = Rt;
            if (_addReaderButton is not null) _addReaderButton.IsEnabled = rt is { ReadOnly: false };
            var readers = rt?.CardReaders() ?? [];
            string shape = string.Join(";", readers.Select(r => $"{r.Config.Id}:{r.Config.PointId}"));
            if (shape != _cardShape)
            {
                _cardShape = shape;
                _readerCards.Children.Clear();
                _cardViews.Clear();
                foreach (var r in readers) _readerCards.Children.Add(BuildReaderCard(r));
                if (readers.Count == 0 && rt is not null)
                {
                    _readerCards.Children.Add(new TextBlock
                    {
                        Text = En ? "No reader yet — use \"Add Reader\"." : "Henüz reader yok — \"Reader Ekle\" ile bağlayın.",
                        Style = (Style)FindResource("Small"), VerticalAlignment = VerticalAlignment.Center,
                    });
                }
            }
            if (rt is null) return;
            foreach (var r in readers)
            {
                if (!_cardViews.TryGetValue(r.Config.Id, out var v)) continue;
                var light = rt.GetReaderLight(r);
                var brush = OpsStatus.LightBrush(light.Color);
                v.Light.Fill = brush;
                v.Card.BorderBrush = brush;
                v.Name.Text = r.Config.Name;
                v.Point.Text = CardPointText(rt, r);
                string ip = rt.DataClass == DataClass.Sim ? (En ? "virtual" : "sanal") : EventRuntime.KnownHost(r.Config) ?? (En ? "no IP" : "IP yok");
                v.Info.Text = $"{ip}  ·  {r.TagReads.ToString("N0", CultureInfo.CurrentCulture)} {(En ? "reads" : "okuma")}";
                v.Card.ToolTip = $"{r.Config.Name} — {light.Text}\n{light.Detail}";
            }
        }
        catch (Exception ex)
        {
            Rt?.LogError("Reader kartları güncellenemedi", ex);
        }
    }

    private string CardPointText(EventRuntime rt, ReaderRuntime r)
    {
        // Revizyon 55: Reader Yönetimi ile aynı ad (motor parkurunda hem Start hem Finish → "Start / Finish").
        return rt.Engine.Points.FirstOrDefault(p => p.Id == r.Config.PointId) is { } point ? rt.PointRoleName(point) : Vm.PointName(r.Config.PointId);
    }

    private Border BuildReaderCard(ReaderRuntime r)
    {
        int id = r.Config.Id;
        var light = new Ellipse { Width = 10, Height = 10, Fill = Theme.Brush("RedBrush"), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Brush("TextBrush") };
        var top = new DockPanel();
        DockPanel.SetDock(light, Dock.Left);
        top.Children.Add(light);
        top.Children.Add(name);
        var point = new TextBlock { FontSize = 11, Foreground = Theme.Brush("AccentBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(17, 1, 0, 0) };
        var info = new TextBlock { FontSize = 11, Foreground = Theme.Brush("MutedBrush"), FontFamily = new FontFamily("Consolas"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(17, 1, 0, 0) };
        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(point);
        stack.Children.Add(info);
        var card = new Border
        {
            Width = 190, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(9, 5, 9, 5), CornerRadius = new CornerRadius(4),
            Background = Theme.Brush("Panel2Brush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1), Child = stack,
            Cursor = Cursors.Hand, Tag = "readercard:" + id, ContextMenu = new ContextMenu(),
        };
        card.MouseLeftButtonUp += (_, _) => OpsWindows.ShowReaderDashboard(this, id);
        card.ContextMenuOpening += (_, e) =>
        {
            if (Rt?.Readers.FirstOrDefault(x => x.Config.Id == id) is not { } reader)
            {
                e.Handled = true;
                return;
            }
            card.ContextMenu = BuildReaderMenu(reader);
        };
        _cardViews[id] = new ReaderCardView { Card = card, Light = light, Name = name, Point = point, Info = info };
        return card;
    }

    private void ReaderList_RightClick(object sender, MouseButtonEventArgs e)
    {
        foreach (var d in UiTree.SelfAndAncestors(e.OriginalSource))
        {
            if (d is ListBoxItem { DataContext: ReaderRow { Runtime: { } reader } } item)
            {
                var menu = BuildReaderMenu(reader);
                menu.PlacementTarget = item;
                menu.IsOpen = true;
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>Revizyon 54: bütün reader'lar (Start, TP, Finish; ana ekran kartı ve sağ panel) için TEK sağ tık menüsü.</summary>
    internal ContextMenu BuildReaderMenu(ReaderRuntime reader)
    {
        int id = reader.Config.Id;
        bool connected = reader.HasSession || reader.State != ConnectionState.Disconnected;
        bool writable = Rt is { ReadOnly: false };
        var menu = new ContextMenu { Tag = "readermenu:" + id };
        MenuItem Item(string tag, string text, Action action, bool enabled = true, string? tip = null)
        {
            var item = new MenuItem { Header = text, Tag = tag, IsEnabled = enabled, ToolTip = tip };
            if (tip is not null) ToolTipService.SetShowOnDisabled(item, true);
            item.Click += (_, _) => Guard(text, action);
            menu.Items.Add(item);
            return item;
        }
        Item("connect", connected ? (En ? "Disconnect" : "Bağlantıyı Kes") : (En ? "Connect" : "Bağlan"), () => ToggleReaderConnection(id), writable);
        Item("settings", En ? "Settings" : "Ayarlar", () => ShowReaderSettings(id));
        Item("clear", En ? "Clear Reader" : "Reader'ı Temizle", () => ShowClearReader(id), EventRuntime.ReaderCommands.ClearSupported && writable,
            EventRuntime.ReaderCommands.ClearReason);
        Item("clock", En ? "Synchronise Time" : "Zamanı Eşitle", () => ShowSyncClock(id));
        menu.Items.Add(new Separator());
        Item("delete", En ? "Delete" : "Sil", () => _ = RemoveReaderAsync(id), writable);
        return menu;
    }

    private void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            Rt?.LogWarn($"Reader işlemi yapılamadı: {what}", ex.Message);
            if (!_skipReaderQuestions) FormDialog.Error(this, ex.Message);
        }
    }

    internal void ToggleReaderConnection(int readerId)
    {
        if (Rt is not { } rt || rt.Readers.FirstOrDefault(r => r.Config.Id == readerId) is not { } reader) return;
        // Bağlantı kesilse de alınmış okumalar ve yarış verisi korunur; yeniden bağlanınca okuma akışı kaldığı yerden devam eder.
        if (reader.HasSession || reader.State != ConnectionState.Disconnected) _ = DisconnectSafelyAsync(rt, readerId);
        else rt.Connect(readerId);
        RefreshReaderCards();
    }

    private async Task DisconnectSafelyAsync(EventRuntime rt, int readerId)
    {
        try
        {
            await rt.DisconnectAsync(readerId);
        }
        catch (Exception ex)
        {
            rt.LogError("Reader bağlantısı kesilemedi", ex);
        }
    }

    // ------------------------------------------------------------------ Reader Ekle

    /// <summary>Son "Reader Ekle" sonucu (tanılama).</summary>
    internal DirectReaderResult? LastAddedReader { get; private set; }

    /// <summary>Reader Ekle penceresi: IP, (gelişmiş) port, ölçüm noktası → Bağlan. Bilgisayar sorulmaz (ana makine).</summary>
    internal void ShowAddReader(string? ip = null, int? pointId = null, int? port = null)
    {
        if (!NeedEvent() || Rt is not { } rt) return;
        var choices = rt.ReaderPointChoices();
        if (choices.Count == 0)
        {
            FormDialog.Error(this, En ? "Define distances and course points first." : "Önce mesafeleri ve parkur noktalarını tanımlayın.");
            return;
        }
        int defaultPoint = pointId ?? rt.DefaultReaderPointId() ?? choices[0].PointId;
        var d = new FormDialog(En ? "Add Reader" : "Reader Ekle", this, 420, En ? "Connect" : "Bağlan");
        var ipBox = d.AddText(En ? "Reader IP address" : "Reader IP adresi", ip ?? "");
        var pointBox = d.AddCombo(En ? "Measuring point" : "Ölçüm noktası", choices.Select(c => (c.Text, (object?)c.PointId)), defaultPoint);
        var portBox = new TextBox { Text = (port ?? Vm.Settings.Port).ToString(CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
        var advanced = new Expander
        {
            Header = En ? "Advanced" : "Gelişmiş", Margin = new Thickness(0, 10, 0, 0), IsExpanded = port is not null,
            Content = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Children = { new TextBlock { Text = "Port", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 0, 0, 4) }, portBox } },
        };
        d.AddElement(advanced);
        d.AddNote(En ? "The reader is connected to this main computer over Ethernet; no computer name or IP is needed. Only a TCP connection is opened (no commands are sent to the reader)."
                     : "Reader bu ana makineye Ethernet ile bağlıdır; bilgisayar adı / IP'si gerekmez. Yalnızca TCP bağlantısı açılır (reader'a komut gönderilmez).");
        d.Validate = () =>
        {
            if (!int.TryParse(portBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p)) return En ? "Enter a valid port." : "Geçerli bir port girin.";
            if (pointBox.SelectedValue is not int point) return En ? "Choose a measuring point." : "Ölçüm noktası seçin.";
            LastAddedReader = rt.AddDirectReader(ipBox.Text, p, point);
            return null;
        };
        if (_skipReaderQuestions)
        {
            // Tanılama: pencere gösterilmeden aynı doğrulama yolu.
            string? problem = d.Validate();
            d.Close();
            if (problem is not null) throw new ArgumentException(problem);
        }
        else if (d.ShowDialog() != true) return;
        _cardShape = "";
        RefreshReaderCards();
        if (LastAddedReader is { } added) Vm.SetStatus(added.Message);
    }

    // ------------------------------------------------------------------ Ayarlar

    internal void ShowReaderSettings(int readerId)
    {
        if (Rt is not { } rt || rt.Readers.FirstOrDefault(r => r.Config.Id == readerId) is not { } reader) return;
        var d = new FormDialog((En ? "Reader settings — " : "Reader Ayarları — ") + reader.Config.Name, this, 560, Loc.T("Dlg.Close"), showCancel: false);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var details = rt.GetReaderDetails(reader);
        for (int i = 0; i < details.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = details[i].Label, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 3, 8, 3) };
            var value = new TextBlock { Text = details[i].Value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), Foreground = Theme.Brush("TextBrush") };
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }
        d.AddElement(grid);
        d.AddNote(En ? "Reader firmware settings are not changed by YBT. Unsupported settings are not shown. Name / IP / port are edited in Reader Management (while disconnected)."
                     : "Reader firmware ayarları YBT tarafından değiştirilmez; desteklenmeyen ayarlar gösterilmez. Ad / IP / port Reader Yönetimi'nden (bağlı değilken) düzenlenir.");
        if (!_skipReaderQuestions) d.ShowDialog();
        else d.Close();
    }

    // ------------------------------------------------------------------ Reader'ı Temizle

    internal ReaderCommandResult? ShowClearReader(int readerId)
    {
        if (Rt is not { } rt) return null;
        // Komut doğrulanmadı: menüde pasif. Buraya yine de gelinirse hiçbir şey silinmez, istek kayda geçer.
        var result = rt.ClearReaderMemory(readerId);
        if (!_skipReaderQuestions) FormDialog.Info(this, En ? "Clear Reader" : "Reader'ı Temizle", result.Message);
        return result;
    }

    // ------------------------------------------------------------------ Zamanı Eşitle

    /// <summary>Son eşitleme denemesinin sonucu (tanılama).</summary>
    internal ReaderCommandResult? LastClockResult { get; private set; }

    internal void ShowSyncClock(int readerId)
    {
        if (Rt is not { } rt || rt.Readers.FirstOrDefault(r => r.Config.Id == readerId) is not { } reader) return;
        var before = rt.GetReaderClock(reader);
        rt.LogInfo($"Zamanı Eşitle penceresi açıldı: {reader.Config.Name} — {EventRuntime.ClockText(before)}. {before.Reason}");
        var d = new FormDialog((En ? "Synchronise time — " : "Zamanı Eşitle — ") + reader.Config.Name, this, 520, Loc.T("Dlg.Close"), showCancel: false);
        var info = d.AddNote("");
        info.FontSize = 12.5;
        var result = d.AddNote("");
        void Show()
        {
            var c = rt.GetReaderClock(reader);
            string F(DateTime? t) => t is DateTime x ? x.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "—";
            info.Text = (En ? "Reader clock (estimated): " : "Reader saati (tahmini): ") + F(c.ReaderClockNow) + "\n" +
                        (En ? "Reference (Türkiye, NTP): " : "Referans saat (Türkiye, NTP): ") + F(c.ReferenceNow) + "\n" +
                        (En ? "Difference: " : "Saat farkı: ") + EventRuntime.ClockText(c) + "\n" +
                        (En ? "Tolerance: ±" : "Tolerans: ±") + c.Tolerance.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms\n\n" + c.Reason;
            info.Foreground = Theme.Brush(c.Verified ? "GreenBrush" : "AmberBrush");
        }
        Show();
        d.AddExtraButton(En ? "Measure reference again" : "Referansı Yeniden Ölç", () => _ = RefreshReferenceAsync(Show));
        d.AddExtraButton(En ? "Synchronise" : "Eşitle", () =>
        {
            if (!_skipReaderQuestions && !FormDialog.Confirm(this, En
                    ? "Changing the reader clock during a race can affect passing times. Past raw read times are never changed. Continue?"
                    : "Yarış sırasında reader saatini değiştirmek geçiş zamanlarını etkileyebilir. Geçmiş ham kayıtların zamanları değişmez. Devam edilsin mi?")) return;
            LastClockResult = rt.SyncReaderClock(readerId, Environment.UserName);
            result.Text = (LastClockResult.Done ? "✓ " : (En ? "Not synchronised: " : "Eşitlenmedi: ")) + LastClockResult.Message;
            result.Foreground = Theme.Brush(LastClockResult.Done ? "GreenBrush" : "AmberBrush");
            Show();
        });
        if (_skipReaderQuestions)
        {
            LastClockResult = rt.SyncReaderClock(readerId, "tanılama");
            d.Close();
        }
        else d.ShowDialog();
    }

    private async Task RefreshReferenceAsync(Action after)
    {
        try
        {
            await Vm.RefreshReferenceNowAsync();
        }
        catch (Exception ex)
        {
            Rt?.LogError("Referans saat ölçülemedi", ex);
        }
        after();
    }

    // ------------------------------------------------------------------ Sil

    internal async Task<string?> RemoveReaderAsync(int readerId)
    {
        try
        {
            if (Rt is not { } rt) return null;
            var impact = rt.GetReaderRemovalImpact(readerId);
            var c = impact.Reader.Config;
            string question = (En ? $"Remove reader \"{c.Name}\" ({c.Host}:{c.Port}) from this race?" : $"\"{c.Name}\" ({c.Host}:{c.Port}) reader'ı bu yarıştan kaldırılsın mı?") + "\n\n" +
                              (En ? "Point: " : "Nokta: ") + impact.PointName + "\n" +
                              (En ? "Affected distances: " : "Etkilenen mesafeler: ") + (impact.Races.Count > 0 ? string.Join(", ", impact.Races) : "—") + "\n" +
                              (En ? $"Raw chip reads: {impact.RawReads:N0} (kept)" : $"Ham chip okuması: {impact.RawReads:N0} (korunur)") + "\n\n" +
                              (En ? "The connection and active assignment are removed. Raw reads, results, operation history and the device inventory are NOT deleted."
                                  : "Bağlantı ve aktif atama kaldırılır. Ham okumalar, sporcu dereceleri, işlem geçmişi ve cihaz envanteri SİLİNMEZ.");
            if (!_skipReaderQuestions && !FormDialog.Confirm(this, question)) return null;
            string message = await rt.RemoveReaderFromRaceAsync(readerId);
            _cardShape = "";
            RefreshReaderCards();
            Vm.SetStatus(message);
            return message;
        }
        catch (Exception ex)
        {
            Rt?.LogError("Reader kaldırılamadı", ex);
            if (!_skipReaderQuestions) FormDialog.Error(this, ex.Message);
            return null;
        }
    }
}
