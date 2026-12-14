using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 80: Geri Al onay penceresi (koyu antrasit / turuncu tema; standart beyaz Windows uyarısı DEĞİL). İşlem açıklaması, işlem zamanı,
/// etkilenen sporcular (göğüs no + ad), şu anki ve geri yüklenecek değer, toplam kayıt sayısı, otomatik yeniden hesaplanan ara dereceler.
/// Varsayılan düğme "Vazgeç" (Enter / ESC / pencereyi kapatmak = Vazgeç); yalnızca "Evet, Geri Al" geri alır.
/// </summary>
public sealed class UndoConfirmDialog : Window
{
    public const string Question = "Aşağıdaki işlemi geri almak istediğinizden emin misiniz?";
    public const string YesText = "Evet, Geri Al";
    public const string NoText = "Vazgeç";

    internal Button YesButton { get; }
    internal Button NoButton { get; }
    internal UndoPreview Preview { get; }
    internal DataGrid Grid { get; }
    internal TextBlock? StaleNote { get; }
    internal TextBlock? RecalculatedNote { get; }
    internal TextBlock? BlockerNote { get; }

    public UndoConfirmDialog(Window? owner, UndoPreview preview, bool stale)
    {
        Preview = preview;
        Title = "Geri Al — Onay";
        if (owner is { IsLoaded: true }) Owner = owner;
        Width = Math.Min(1000, SystemParameters.WorkArea.Width - 40);
        SizeToContent = SizeToContent.Height;
        MinWidth = 620;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Background = Theme.Brush("PanelBrush");
        Foreground = Theme.Brush("TextBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;

        var body = new StackPanel { Margin = new Thickness(20, 16, 20, 8) };
        body.Children.Add(new TextBlock { Text = Question, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Tag = "undo:question" });

        var info = new StackPanel();
        info.Children.Add(new TextBlock { Text = preview.Description, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.Brush("AccentBrush"), Tag = "undo:description" });
        string at = preview.AtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        info.Children.Add(new TextBlock { Text = $"İşlem zamanı: {at}" + (preview.UserName.Length > 0 ? $"  ·  Yapan: {preview.UserName}" : ""),
            Margin = new Thickness(0, 4, 0, 0), Tag = "undo:time" });
        info.Children.Add(new TextBlock { Text = "Etkilenen: " + preview.CountText(), Margin = new Thickness(0, 4, 0, 0), FontWeight = FontWeights.SemiBold,
            Tag = "undo:counts" });
        body.Children.Add(new Border
        {
            Background = Theme.Brush("Panel2Brush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = info,
        });

        if (stale)
        {
            StaleNote = Note("Bu pencere açıkken kayıtlar değişti (yeni veri geldi ya da kayıt düzenlendi). Aşağıdaki bilgiler GÜNCELDİR; lütfen yeniden kontrol edin.",
                "AccentBrush", "undo:stale");
            body.Children.Add(StaleNote);
        }
        if (preview.Recalculated > 0)
        {
            RecalculatedNote = Note($"Bu işlemle otomatik olarak yeniden hesaplanan {preview.Recalculated} ara derece de geri alınacak (aşağıda \"otomatik\" işaretli satırlar).",
                "AccentBrush", "undo:recalculated");
            body.Children.Add(RecalculatedNote);
        }

        var rows = preview.Items.Select(i => new Row(i.Bib, i.Name, i.What, i.Current, i.Previous, i.Recalculated ? "otomatik" : "")).ToList();
        Grid = FormDialog.MakeGrid(rows, ("Göğüs No", nameof(Row.Bib), 76, true), ("Ad Soyad", nameof(Row.Name), 160, false),
            ("Alan / Nokta", nameof(Row.What), 210, false), ("Şu Anki Değer", nameof(Row.Current), 150, true),
            ("Geri Yüklenecek Değer", nameof(Row.Previous), 230, true), ("Not", nameof(Row.Note), 80, false));
        Grid.MaxHeight = 300;
        Grid.Margin = new Thickness(0, 12, 0, 0);
        Grid.IsReadOnly = true;
        Grid.Tag = "undo:items";
        GridLook.Apply(Grid);
        body.Children.Add(Grid);
        if (preview.Records > preview.Items.Count && preview.Items.Count > 0)
        {
            body.Children.Add(Note($"Tabloda ilk {preview.Items.Count} satır gösteriliyor; toplam {preview.Records} kayıt geri alınacak.", "MutedBrush", "undo:limit"));
        }
        body.Children.Add(Note("Ham chip okumaları değişmez. Kayıtlar silinmez; \"geri alındı\" olarak işaretlenir ve geçmişte kalır.", "MutedBrush", "undo:note"));
        if (preview.Blocker is { } blocker)
        {
            BlockerNote = Note(blocker, "RedBrush", "undo:blocker");
            body.Children.Add(BlockerNote);
        }

        YesButton = new Button { Content = YesText, MinWidth = 130, Style = (Style)Application.Current.Resources["PrimaryButton"], IsEnabled = preview.CanUndo, Tag = "undo:yes" };
        NoButton = new Button { Content = NoText, MinWidth = 110, IsDefault = true, IsCancel = true, Margin = new Thickness(10, 0, 0, 0), Tag = "undo:no" };
        YesButton.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 8, 20, 16) };
        buttons.Children.Add(YesButton);
        buttons.Children.Add(NoButton);

        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = dock;
        Loaded += (_, _) => NoButton.Focus();   // güvenli varsayılan
        WindowFrame.Apply(this);

        static TextBlock Note(string text, string brush, string tag) => new()
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = Theme.Brush(brush), Tag = tag,
        };
    }

    /// <summary>Tablo satırı (salt okunur).</summary>
    internal sealed record Row(string Bib, string Name, string What, string Current, string Previous, string Note);
}

/// <summary>
/// Revizyon 80: YBT'deki BÜTÜN geri alma yollarının (ana ekran Geri Al düğmesi ve Ctrl+Z, YBT Asistan düğmesi ve "geri al" komutu, Manuel Derece
/// Girişi, Toplu Derece) ortak akışı: önizleme → onay penceresi → <see cref="EventRuntime.ConfirmUndo"/>. Pencere açıkken kayıtlar değiştiyse
/// hiçbir şey yazılmaz ve güncel önizleme yeniden sorulur. Bilgi / hata iletileri de koyu temalı (<see cref="ThemedMessage"/>).
/// </summary>
internal static class UndoConfirm
{
    /// <summary>Tanılama: pencere açmadan verilecek yanıt (null = gerçek pencere). Her soruda çağrılır; true = "Evet, Geri Al".</summary>
    internal static Func<UndoPreview, bool, bool>? AutoAnswer { get; set; }

    /// <summary>Tanılama: son gösterilen önizleme ve gösterim sayısı.</summary>
    internal static UndoPreview? LastShown { get; private set; }
    internal static bool LastShownStale { get; private set; }
    internal static int ShownCount { get; private set; }

    /// <summary>Tanılama / iletiler sessiz (bilgi / hata penceresi açılmaz).</summary>
    internal static bool Quiet { get; set; }

    /// <summary>
    /// Onaylı geri alma. <paramref name="preview"/> geri alınacak işlemin önizlemesini üretir (null = geri alınacak işlem yok). Vazgeç / ESC /
    /// kapatma → hiçbir şey yazılmaz, sonuç Done=false. Engel varsa pencere nedeniyle gösterilir, "Evet, Geri Al" pasiftir.
    /// </summary>
    internal static UndoConfirmResult Run(Window owner, EventRuntime rt, Func<UndoPreview?> preview, string nothingMessage)
    {
        UndoPreview? p;
        try
        {
            p = preview();
        }
        catch (Exception ex)
        {
            rt.LogError("Geri alma önizlemesi hazırlanamadı", ex);
            ShowError(owner, "Geri alma önizlemesi hazırlanamadı; hiçbir şey değiştirilmedi. " + ex.Message);
            return new UndoConfirmResult(false, ex.Message);
        }
        if (p is null)
        {
            ShowInfo(owner, nothingMessage);
            return new UndoConfirmResult(false, nothingMessage);
        }
        bool stale = false;
        for (int round = 0; round < 10; round++)
        {
            if (!Ask(owner, p, stale)) return new UndoConfirmResult(false, p.Blocker ?? "Geri alma iptal edildi (Vazgeç); hiçbir şey değiştirilmedi.");
            UndoConfirmResult r;
            try
            {
                r = rt.ConfirmUndo(p);
            }
            catch (Exception ex)
            {
                rt.LogError("Geri alma yapılamadı", ex);
                ShowError(owner, ex.Message);
                return new UndoConfirmResult(false, ex.Message);
            }
            if (r.Changed is { } fresh)
            {
                p = fresh;
                stale = true;
                continue;
            }
            if (!r.Done) ShowError(owner, r.Message);
            return r;
        }
        const string giveUp = "Kayıtlar sürekli değiştiği için geri alma yapılamadı; hiçbir şey değiştirilmedi. Biraz sonra yeniden deneyin.";
        ShowError(owner, giveUp);
        return new UndoConfirmResult(false, giveUp);
    }

    private static bool Ask(Window owner, UndoPreview p, bool stale)
    {
        LastShown = p;
        LastShownStale = stale;
        ShownCount++;
        if (AutoAnswer is { } auto) return auto(p, stale) && p.CanUndo;
        var d = new UndoConfirmDialog(owner, p, stale);
        return d.ShowDialog() == true && p.CanUndo;
    }

    /// <summary>"Geri alınacak işlem yok" gibi bilgi iletisi (koyu tema; tanılamada sessiz).</summary>
    internal static void Info(Window owner, string message) => ShowInfo(owner, message);

    private static void ShowInfo(Window owner, string message)
    {
        if (!Quiet && AutoAnswer is null) ThemedMessage.Show(owner, "Geri Al", message);
    }

    private static void ShowError(Window owner, string message)
    {
        if (!Quiet && AutoAnswer is null) ThemedMessage.Show(owner, "Geri Al", message, error: true);
    }
}

/// <summary>Revizyon 80: koyu temalı tek düğmeli bilgi / hata iletisi (standart beyaz Windows uyarısı yerine).</summary>
internal static class ThemedMessage
{
    internal static void Show(Window? owner, string title, string message, bool error = false)
    {
        var d = new FormDialog(title, owner is { IsLoaded: true } ? owner : null, 480, Loc.T("Dlg.Ok"), showCancel: false);
        var text = d.AddNote(message);
        text.FontSize = 13;
        text.Margin = new Thickness(0);
        if (error) text.Foreground = Theme.Brush("RedBrush");
        d.ShowDialog();
    }
}
