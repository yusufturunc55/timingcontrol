using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 84: "Yarışı Sıfırla" onay penceresi (koyu antrasit / turuncu tema; standart beyaz Windows uyarısı DEĞİL). Başlamış her mesafe için
/// seçim kutusu (birden çok mesafe başladıysa yalnızca seçilenler sıfırlanır), resmi start, geçen süre, start alan / finish yapan sporcu ve
/// sıfırlanacak sonuç bilgileri. Varsayılan "Vazgeç" (Enter / ESC / pencereyi kapatmak = Vazgeç).
/// </summary>
public sealed class RaceResetDialog : Window
{
    public const string Question = "Yarışı sıfırlamak istediğinizden emin misiniz?";
    public const string YesText = "Evet, Yarışı Sıfırla";
    public const string NoText = "Vazgeç";

    internal Button YesButton { get; }
    internal Button NoButton { get; }
    internal RaceResetPreview Preview { get; }
    internal IReadOnlyDictionary<int, CheckBox> Checks { get; }
    internal TextBlock? StaleNote { get; }

    /// <summary>Seçilen mesafeler (onaydan sonra).</summary>
    public IReadOnlyList<int> SelectedRaceIds => [.. Checks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key)];

    public RaceResetDialog(Window? owner, RaceResetPreview preview, IReadOnlyCollection<int>? selected, bool stale)
    {
        Preview = preview;
        Title = "Yarışı Sıfırla — Onay";
        if (owner is { IsLoaded: true }) Owner = owner;
        Width = Math.Min(860, SystemParameters.WorkArea.Width - 40);
        SizeToContent = SizeToContent.Height;
        MinWidth = 560;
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
        body.Children.Add(new TextBlock { Text = Question, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Tag = "reset:question" });
        if (stale)
        {
            StaleNote = Note("Bu pencere açıkken yarış durumu değişti (yeni START verildi ya da başka bir sıfırlama yapıldı). Aşağıdaki bilgiler GÜNCELDİR; lütfen yeniden kontrol edin.",
                "AccentBrush", "reset:stale");
            body.Children.Add(StaleNote);
        }
        if (preview.Items.Count > 1)
            body.Children.Add(Note("Birden çok mesafe başladı. Yalnızca işaretli mesafeler sıfırlanır; diğerleri etkilenmez.", "MutedBrush", "reset:multi"));

        var checks = new Dictionary<int, CheckBox>();
        foreach (var item in preview.Items)
        {
            var box = new StackPanel();
            var check = new CheckBox
            {
                Content = item.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush("AccentBrush"),
                IsChecked = selected is null || selected.Contains(item.RaceId), Tag = "reset:race:" + item.RaceId, IsEnabled = preview.Items.Count > 1,
            };
            check.Checked += (_, _) => UpdateYes();
            check.Unchecked += (_, _) => UpdateYes();
            checks[item.RaceId] = check;
            box.Children.Add(check);
            box.Children.Add(Line($"Resmi start: {TimeFormat.DateClock(item.Gun)}" + (item.Groups.Count > 0 ? $"  ·  Grup startları: {string.Join(", ", item.Groups)}" : "")));
            box.Children.Add(Line($"Geçen süre: {(item.Elapsed is { } e && e >= TimeSpan.Zero ? RaceDegree.Text(TimeSpan.FromSeconds(Math.Floor(e.TotalSeconds))) : "—")}  ·  Deneme: {item.Attempt}"));
            box.Children.Add(Line($"Start alan sporcu: {item.Started}  ·  Finish yapan sporcu: {item.Finished}"));
            box.Children.Add(Line($"Sıfırlanacak sonuçlar: {item.Passes} geçiş derecesi (START, ara, FINISH; elle girilen {item.ManualPasses}), Gun / Mat Time, genel ve kategori sıralamaları, sayaçlar"
                                  + (item.Estimates > 0 ? $", {item.Estimates} tahmini ara geçiş" : "") + ", Parkur Takibi."));
            if (item.StatusOverrides > 0) box.Children.Add(Line($"Elle verilen sporcu durumları (DNS / DNF / DSQ: {item.StatusOverrides}) korunur."));
            if (item.Blocker is { } b) box.Children.Add(Note(b, "RedBrush", "reset:blocker:" + item.RaceId));
            body.Children.Add(new Border
            {
                Background = Theme.Brush("Panel2Brush"), BorderBrush = Theme.Brush("BorderBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = box,
            });
        }
        Checks = checks;
        body.Children.Add(Note("Korunanlar: sporcular, StartList, chip eşleştirmeleri, parkur ve yarış yapılandırması. Ham chip okumaları SİLİNMEZ ve değişmez; önceki "
                               + "denemenin okumaları ayrı deneme olarak arşivde kalır, yeni sonuçlara girmez. Reader bağlantıları kesilmez, reader hafızası ve saati "
                               + "değişmez, veri toplama sürer. İşlemden önce güvenlik yedeği alınır.", "MutedBrush", "reset:note"));

        YesButton = new Button { Content = YesText, MinWidth = 160, Style = (Style)Application.Current.Resources["PrimaryButton"], Tag = "reset:yes" };
        NoButton = new Button { Content = NoText, MinWidth = 110, IsDefault = true, IsCancel = true, Margin = new Thickness(10, 0, 0, 0), Tag = "reset:no" };
        YesButton.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 8, 20, 16) };
        buttons.Children.Add(YesButton);
        buttons.Children.Add(NoButton);
        UpdateYes();

        var dock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(buttons);
        dock.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = dock;
        Loaded += (_, _) => NoButton.Focus();   // güvenli varsayılan
        WindowFrame.Apply(this);

        static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 3, 0, 0) };
        static TextBlock Note(string text, string brush, string tag) => new()
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = Theme.Brush(brush), Tag = tag,
        };
    }

    private void UpdateYes()
    {
        if (YesButton is null) return;   // kurulum sırasında
        YesButton.IsEnabled = SelectedRaceIds.Count > 0;   // grup engeli onayda servis tarafından denetlenir (seçime göre)
    }
}

/// <summary>
/// Revizyon 84: Yarışı Sıfırla akışı — önizleme → onay penceresi → <see cref="EventRuntime.ResetRaces"/>. Pencere açıkken yarış durumu değiştiyse
/// hiçbir şey yazılmaz ve güncel bilgi yeniden sorulur.
/// </summary>
internal static class RaceResetConfirm
{
    /// <summary>Tanılama: pencere açmadan verilecek yanıt (seçilecek mesafeler; null = Vazgeç). Her soruda çağrılır.</summary>
    internal static Func<RaceResetPreview, bool, IReadOnlyList<int>?>? AutoAnswer { get; set; }

    internal static RaceResetPreview? LastShown { get; private set; }
    internal static int ShownCount { get; private set; }

    internal static RaceResetResult? Run(Window owner, EventRuntime rt, bool quiet)
    {
        RaceResetPreview p;
        try
        {
            p = rt.PreviewRaceReset();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            rt.LogError("Yarışı Sıfırla önizlemesi hazırlanamadı", ex);
            if (!quiet) ThemedMessage.Show(owner, "Yarışı Sıfırla", "Önizleme hazırlanamadı; hiçbir şey değiştirilmedi. " + ex.Message, true);
            return null;
        }
        if (p.Items.Count == 0)
        {
            if (!quiet) ThemedMessage.Show(owner, "Yarışı Sıfırla", "Başlamış yarış yok; sıfırlanacak bir şey bulunmadı.");
            return null;
        }
        IReadOnlyCollection<int>? selected = null;
        bool stale = false;
        for (int round = 0; round < 10; round++)
        {
            LastShown = p;
            ShownCount++;
            IReadOnlyList<int>? chosen;
            if (AutoAnswer is { } auto) chosen = auto(p, stale);
            else
            {
                var d = new RaceResetDialog(owner, p, selected, stale);
                chosen = d.ShowDialog() == true ? d.SelectedRaceIds : null;
            }
            if (chosen is null || chosen.Count == 0)
            {
                rt.LogInfo("Yarışı Sıfırla iptal edildi (Vazgeç); hiçbir şey değiştirilmedi.");
                return new RaceResetResult(false, false, "Vazgeçildi.", [], null);
            }
            try
            {
                // Seçime göre önizleme yeniden kurulur (seçilmeyen mesafe parmak izine girmez); pencere açıkken değişen durum yakalanır.
                var subset = rt.PreviewRaceReset(chosen);
                var shownSubset = p.Items.Where(i => chosen.Contains(i.RaceId)).ToList();
                bool changed = subset.Items.Count != shownSubset.Count
                               || subset.Items.Zip(shownSubset.OrderBy(i => i.RaceId)).Any(x => x.First.RaceId != x.Second.RaceId || x.First.Gun != x.Second.Gun || x.First.Attempt != x.Second.Attempt);
                var r = changed
                    ? new RaceResetResult(false, true, "Durum değişti.", [], rt.PreviewRaceReset())
                    : rt.ResetRaces(chosen, Environment.UserName, subset.Fingerprint);
                if (r.Changed)
                {
                    p = rt.PreviewRaceReset();
                    selected = chosen;
                    stale = true;
                    if (p.Items.Count == 0) return r;
                    continue;
                }
                return r;
            }
            catch (InvalidOperationException ex)
            {
                rt.LogWarn("Yarışı Sıfırla yapılamadı", ex.Message);
                if (!quiet) ThemedMessage.Show(owner, "Yarışı Sıfırla", ex.Message + " Hiçbir şey değiştirilmedi.", true);
                return new RaceResetResult(false, false, ex.Message, [], null);
            }
        }
        if (!quiet) ThemedMessage.Show(owner, "Yarışı Sıfırla", "Yarış durumu sürekli değiştiği için sıfırlama yapılamadı; hiçbir şey değiştirilmedi.", true);
        return null;
    }
}
