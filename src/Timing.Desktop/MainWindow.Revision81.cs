using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;
using Timing.Clock;
using Timing.Reader;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 81: START görevi olan reader kartında manuel start hazırlığı. Sağ tık "Start Vermeye Hazır" → kart turuncu, "START BEKLENİYOR", büyük
/// START düğmesi; yarış başlamaz, kronometre çalışmaz, reader okumaya devam eder. Hazırlıkta bağlantı kesilirse kart siyah, saat doğruluğu bozulursa
/// kırmızı ve START pasif (renk YALNIZCA ortak ışıktan — READER RENK STANDARDI). START: resmi Gun Start servis tarafında kaydedilir
/// (<see cref="EventRuntime.GiveStart"/>), kart normal ışığına (yeşil) döner. Mevcut menü seçenekleri değişmedi.
/// </summary>
public partial class MainWindow
{
    /// <summary>Son START sonucu (tanılama).</summary>
    internal StartGiven? LastStartGiven { get; private set; }

    private (TextBlock Status, Button Start) BuildStartPrepParts(int readerId)
    {
        var status = new TextBlock
        {
            FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed,
            Tag = "startprep:status:" + readerId,
        };
        var start = new Button
        {
            Content = "START", FontSize = 26, FontWeight = FontWeights.Bold, Height = 54, Margin = new Thickness(0, 6, 0, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed, Tag = "startprep:go:" + readerId,
            Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20)), BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand,
        };
        start.Click += (_, e) =>
        {
            e.Handled = true;   // kartın Dashboard açan tıklamasına gitmesin
            GiveStartFromCard(readerId);
        };
        start.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return (status, start);
    }

    /// <summary>Kartı hazırlık durumuna göre boyar (1 sn'lik kart yenilemesinde çağrılır).</summary>
    private void ApplyStartPrep(ReaderCardView v, EventRuntime rt, ReaderRuntime r)
    {
        if (rt.GetStartPrepView(r) is not { } view)
        {
            if (v.Status.Visibility == Visibility.Visible || v.StartButton.Visibility == Visibility.Visible)
            {
                v.Status.Visibility = Visibility.Collapsed;
                v.StartButton.Visibility = Visibility.Collapsed;
                v.Card.Background = Theme.Brush("Panel2Brush");
                v.Card.Width = 190;
                v.Card.BorderThickness = new Thickness(1);
                v.Name.Foreground = Theme.Brush("TextBrush");
                v.Point.Foreground = Theme.Brush("AccentBrush");
                v.Info.Foreground = Theme.Brush("MutedBrush");
            }
            return;
        }
        var color = view.Light.Color;
        Brush back = color switch
        {
            ReaderLightColor.Green => Theme.Brush("AccentBrush"),     // turuncu: START BEKLENİYOR
            _ => OpsStatus.LightBrush(color),                          // siyah = bağlı değil, kırmızı = saat doğrulanmadı
        };
        v.Card.Background = back;
        v.Card.BorderBrush = color == ReaderLightColor.Black ? Theme.Brush("ReaderOutlineBrush") : Brushes.White;
        v.Card.BorderThickness = new Thickness(2);
        v.Card.Width = 240;
        Brush fore = Brushes.White;   // turuncu / kırmızı / siyah zeminde okunaklı
        v.Name.Foreground = fore;
        v.Point.Foreground = fore;
        v.Info.Foreground = fore;
        v.Status.Foreground = fore;
        v.Status.Visibility = Visibility.Visible;
        v.Status.Text = color switch
        {
            ReaderLightColor.Green => "START BEKLENİYOR",
            ReaderLightColor.Black => "READER BAĞLI DEĞİL — START PASİF",
            _ => "SAAT DOĞRULANMADI — START PASİF",
        };
        v.StartButton.Visibility = Visibility.Visible;
        v.StartButton.IsEnabled = view.CanStart && !rt.ReadOnly;
        v.StartButton.Opacity = v.StartButton.IsEnabled ? 1 : 0.45;
        v.Card.ToolTip = $"{r.Config.Name} — START hazırlığı: {view.Prep.TargetText}\n{view.Light.Text}: {view.Light.Detail}";
    }

    /// <summary>Ortak reader menüsüne (kart ve sağ panel) START hazırlığı seçenekleri — yalnızca START görevi olan reader'da.</summary>
    private void AddStartPrepItems(ContextMenu menu, ReaderRuntime reader, Func<string, string, Action, bool, string?, MenuItem> item)
    {
        if (Rt is not { } rt || !rt.HasStartRole(reader)) return;
        int id = reader.Config.Id;
        menu.Items.Add(new Separator());
        if (rt.GetStartPrep(id) is not null)
        {
            item("startprep-cancel", "Start Hazırlığını İptal Et", () => CancelStartPrepFromCard(id), true, null);
            return;
        }
        string? blocked = rt.StartPrepBlocker(reader);
        item("startprep", "Start Vermeye Hazır", () => PrepareStartFromCard(id), blocked is null, blocked);
    }

    /// <summary>"Start Vermeye Hazır": birden çok başlamamış mesafe / grup varsa hangilerine START verileceği sorulur (varsayılan hepsi).</summary>
    internal void PrepareStartFromCard(int readerId, IReadOnlyList<StartPrepTarget>? preset = null)
    {
        if (Rt is not { } rt || rt.Readers.FirstOrDefault(r => r.Config.Id == readerId) is not { } reader) return;
        if (rt.StartPrepBlocker(reader) is { } blocked) throw new InvalidOperationException(blocked);
        var candidates = rt.StartPrepCandidates(reader).Where(t => preset is null || preset.Contains(t)).ToList();
        IReadOnlyList<StartPrepTarget>? chosen = preset;
        if (preset is null && candidates.Count > 1 && !_skipReaderQuestions)
        {
            var d = new FormDialog("Start Vermeye Hazır — " + reader.Config.Name, this, 460, "Hazır");
            d.AddNote("START düğmesine basıldığında resmi Gun Start zamanı aşağıda işaretli mesafelere / gruplara yazılır. Hazırlık yarışı başlatmaz.");
            var boxes = candidates.Select(c => (c, d.AddCheck(c.Name, true))).ToList();
            d.Validate = () => boxes.Any(b => b.Item2.IsChecked == true) ? null : "En az bir mesafe / grup seçin.";
            if (d.ShowDialog() != true) return;
            chosen = [.. boxes.Where(b => b.Item2.IsChecked == true).Select(b => b.c)];
        }
        var prep = rt.PrepareStart(readerId, chosen, Environment.UserName);
        Vm.SetStatus($"START BEKLENİYOR: {prep.TargetText} ({reader.Config.Name}). Yarış henüz başlamadı.");
        RefreshReaderCards();
    }

    internal void CancelStartPrepFromCard(int readerId)
    {
        if (Rt is not { } rt) return;
        if (rt.CancelStartPrep(readerId, Environment.UserName)) Vm.SetStatus("START hazırlığı iptal edildi; resmi start yazılmadı.");
        RefreshReaderCards();
    }

    /// <summary>START düğmesi: saat servis tarafında basıldığı anda alınır; reader yeşil değilse reddedilir.</summary>
    internal void GiveStartFromCard(int readerId)
    {
        if (Rt is not { } rt) return;
        try
        {
            LastStartGiven = rt.GiveStart(readerId, Environment.UserName);
            Vm.SetStatus(LastStartGiven.Message);
            Vm.OfficialStartGivenNow();   // Revizyon 82: merkezi sunucuya / saha bilgisayarlarına beklemeden
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            rt.LogWarn("START verilemedi", ex.Message);
            if (!_skipReaderQuestions) ThemedMessage.Show(this, "START verilmedi", ex.Message, true);
        }
        RefreshReaderCards();
        RefreshStartSelection();
    }
}
