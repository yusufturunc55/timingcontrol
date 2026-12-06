using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 42 — "En Kısa Geçerli Derece" girişi: Saat / Dakika / Saniye kutucukları (Yeni Parkur Mesafesi, Mesafe Düzenle ve
/// Yarış Kurulum Sihirbazı aynı denetimi kullanır). Saniyeye çevirme <see cref="DurationInput"/>'ta; saklanan değer saniyedir.
/// 00:00:00 = kontrol kapalı.
/// </summary>
internal sealed class DurationBoxes : Grid
{
    private readonly TextBox _hours, _minutes, _seconds;

    /// <summary>Kutucuklardan biri değişti.</summary>
    public event EventHandler? Changed;

    public DurationBoxes(int totalSeconds = 0, double boxWidth = double.NaN)
    {
        _hours = Box("Saat (0–99)", boxWidth);
        _minutes = Box("Dakika (0–59)", boxWidth);
        _seconds = Box("Saniye (0–59)", boxWidth);
        ToolTip = "Saat / Dakika / Saniye — 00:00:00 = kontrol kapalı. Kısa mesafede saati 0 bırakın.";
        string[] heads = ["Saat", "Dakika", "Saniye"];
        TextBox[] boxes = [_hours, _minutes, _seconds];
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < 3; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(boxWidth) ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (i < 2) ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var head = new TextBlock { Text = heads[i], FontSize = 10.5, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 2) };
            SetColumn(head, i * 2);
            Children.Add(head);
            SetRow(boxes[i], 1);
            SetColumn(boxes[i], i * 2);
            Children.Add(boxes[i]);
            if (i < 2)
            {
                var colon = new TextBlock { Text = ":", Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
                SetRow(colon, 1);
                SetColumn(colon, i * 2 + 1);
                Children.Add(colon);
            }
        }
        Seconds = totalSeconds;
    }

    private TextBox Box(string tip, double width)
    {
        var b = new TextBox
        {
            FontFamily = new FontFamily("Consolas"), HorizontalContentAlignment = HorizontalAlignment.Center, MaxLength = 2, ToolTip = tip, MinWidth = 40,
        };
        if (!double.IsNaN(width)) b.Width = Math.Max(40, width);
        // Tema stilinin geniş yatay iç boşluğu iki haneyi dar kutuda gizliyordu: yatay boşluk küçültülür, dikey boşluk stilden kalır.
        b.Loaded += (_, _) => b.Padding = new Thickness(2, b.Padding.Top, 2, b.Padding.Bottom);
        b.GotKeyboardFocus += (_, _) => b.SelectAll();
        b.TextChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        return b;
    }

    /// <summary>Kutucuklara saniye değeri yazar (iki haneli: 00 05 30).</summary>
    public int Seconds
    {
        set
        {
            var (h, m, s) = DurationInput.Split(value);
            _hours.Text = h.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            _minutes.Text = m.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            _seconds.Text = s.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Kutucuklar → saniye; hatalıysa kullanıcıya gösterilecek ileti.</summary>
    public bool TryGetSeconds(out int seconds, out string? error) =>
        DurationInput.TryCombine(_hours.Text, _minutes.Text, _seconds.Text, out seconds, out error);

    /// <summary>Değişiklik denetimi için ham kutucuk metinleri.</summary>
    public string RawText => $"{_hours.Text.Trim()}:{_minutes.Text.Trim()}:{_seconds.Text.Trim()}";

    /// <summary>
    /// "ss:dd:sn" metni (tanılama ve önceki tanılamalarla uyum). Okuma: geçerliyse biçimlenmiş değer, değilse ham metin.
    /// Yazma: "ss:dd:sn" ya da "dd:sn" metni kutucuklara bölünür; çözülemezse kutucuklara olduğu gibi yazılmaz (değişmez).
    /// </summary>
    public string Text
    {
        get => TryGetSeconds(out int s, out _) ? DurationInput.Text(s) : RawText;
        set
        {
            if (DistanceEditorWindow.TryParseDuration(value, out int s)) Seconds = s;
        }
    }

    /// <summary>Tanılama: kutucuklara doğrudan metin yazar.</summary>
    internal void SetParts(string hours, string minutes, string seconds)
    {
        _hours.Text = hours;
        _minutes.Text = minutes;
        _seconds.Text = seconds;
    }

    internal (string Hours, string Minutes, string Seconds) Parts => (_hours.Text, _minutes.Text, _seconds.Text);
}
