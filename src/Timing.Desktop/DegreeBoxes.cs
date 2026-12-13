using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 76 — STANDART MANUEL DERECE GİRİŞ BİLEŞENİ. YBT'de manuel yarış derecesi istenen HER yerde bu bileşen kullanılır:
/// yan yana üç sayısal kutu — Saat · Dakika · Saniye (salise / milisaniye kutusu YOK, mutlak geçiş saati istenmez).
/// Varsayılan 0 : 0 : 0; saat 24 ile sınırlı değil (<see cref="DurationInput.MaxDegreeHours"/>), dakika / saniye 0–59; harf, eksi işareti
/// ve aralık dışı değer yazılamaz (yapıştırma da süzülür); TAB ile kutular arasında geçilir; kutudan çıkınca iki haneye tamamlanır (02:05:07).
/// Değer tam saniyedir (kesirli saniye 0). Yeni ekran kendi derece kutusunu YAZMAZ; bunu kullanır.
/// <para>Kullanıcı değiştirdiğinde <see cref="UserChangedEvent"/> (yönlendirilmiş, kabarcık) ve <see cref="Changed"/> yükselir; programın
/// <see cref="Value"/> ataması bu olayları yükseltmez. <see cref="IsEdited"/> kullanıcının kutuya dokunduğunu söyler (boş satır ≠ 00:00:00).</para>
/// </summary>
public class DegreeBoxes : Grid
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(TimeSpan), typeof(DegreeBoxes),
        new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((DegreeBoxes)d).OnValueChanged((TimeSpan)e.NewValue)));

    /// <summary>Kullanıcı kutulardan birini değiştirdi (kabarcık; tablo / pencere düzeyinde dinlenebilir).</summary>
    public static readonly RoutedEvent UserChangedEvent = EventManager.RegisterRoutedEvent(nameof(UserChanged), RoutingStrategy.Bubble,
        typeof(RoutedEventHandler), typeof(DegreeBoxes));

    private readonly TextBox _hours, _minutes, _seconds;
    private readonly int _maxHours;
    private bool _writing;

    /// <summary>Kutucuklardan biri değişti (programın yazması da dahil; geriye uyumluluk).</summary>
    public event EventHandler? Changed;

    public event RoutedEventHandler UserChanged
    {
        add => AddHandler(UserChangedEvent, value);
        remove => RemoveHandler(UserChangedEvent, value);
    }

    public DegreeBoxes() : this(DurationInput.MaxDegreeHours) { }

    /// <param name="maxHours">En büyük saat (yarış derecesi 999; En Kısa Geçerli Derece 99).</param>
    /// <param name="boxWidth">Kutu genişliği (NaN = sütuna yayılır).</param>
    /// <param name="showLabels">Kutuların üstünde "Saat / Dakika / Saniye" etiketleri (tablo satırında başlık sütundadır).</param>
    public DegreeBoxes(int maxHours, double boxWidth = double.NaN, bool showLabels = true)
    {
        _maxHours = maxHours;
        int hourDigits = maxHours.ToString(CultureInfo.InvariantCulture).Length;
        _hours = Box("Saat", $"Saat (0–{maxHours}) — yarış derecesi, günün saati değil", hourDigits, maxHours, boxWidth);
        _minutes = Box("Dakika", "Dakika (0–59)", 2, 59, boxWidth);
        _seconds = Box("Saniye", "Saniye (0–59)", 2, 59, boxWidth);
        string[] heads = ["Saat", "Dakika", "Saniye"];
        TextBox[] boxes = [_hours, _minutes, _seconds];
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < 3; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(boxWidth) ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (i < 2) ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (showLabels)
            {
                var head = new TextBlock { Text = heads[i], FontSize = 10.5, Foreground = Theme.Brush("MutedBrush"), Margin = new Thickness(0, 0, 0, 2) };
                SetColumn(head, i * 2);
                Children.Add(head);
            }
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
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Continue);
        Write(TimeSpan.Zero);
    }

    private TextBox Box(string name, string tip, int maxLength, int max, double width)
    {
        var b = new TextBox
        {
            FontFamily = new FontFamily("Consolas"), HorizontalContentAlignment = HorizontalAlignment.Center, MaxLength = maxLength, ToolTip = tip,
            MinWidth = maxLength > 2 ? 48 : 40, Tag = "degree-part:" + name,
        };
        if (!double.IsNaN(width)) b.Width = Math.Max(b.MinWidth, width);
        InputMethod.SetIsInputMethodEnabled(b, false);
        // Tema stilinin geniş yatay iç boşluğu iki haneyi dar kutuda gizliyordu: yatay boşluk küçültülür, dikey boşluk stilden kalır.
        b.Loaded += (_, _) => b.Padding = new Thickness(2, b.Padding.Top, 2, b.Padding.Bottom);
        b.GotKeyboardFocus += (_, _) => b.SelectAll();
        // Yalnızca rakam; sonuç değer aralık dışındaysa yazılmaz (eksi işareti, harf, boşluk engellenir).
        b.PreviewTextInput += (_, e) => e.Handled = !Accepts(b, e.Text, max);
        b.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space) e.Handled = true;
        };
        DataObject.AddPastingHandler(b, (_, e) =>
        {
            string text = e.DataObject.GetDataPresent(DataFormats.UnicodeText) ? e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "" : "";
            if (!Accepts(b, text.Trim(), max)) e.CancelCommand();
        });
        b.TextChanged += (_, _) => OnTextChanged();
        b.LostKeyboardFocus += (_, _) =>
        {
            // Kutudan çıkınca iki haneye tamamla (boş = 0).
            if (int.TryParse(b.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v <= max) b.Text = v.ToString("00", CultureInfo.InvariantCulture);
            else if (b.Text.Trim().Length == 0) b.Text = "00";
        };
        return b;
    }

    private static bool Accepts(TextBox box, string input, int max)
    {
        if (input.Length == 0 || !input.All(char.IsAsciiDigit)) return false;
        string current = box.Text;
        int start = Math.Min(box.SelectionStart, current.Length);
        string result = current.Remove(start, Math.Min(box.SelectionLength, current.Length - start)).Insert(start, input);
        return result.Length <= box.MaxLength && int.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v <= max;
    }

    private void OnTextChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        if (_writing) return;
        IsEdited = true;
        if (TryGetValue(out var value, out string? _))
        {
            _writing = true;
            try
            {
                SetCurrentValue(ValueProperty, value);   // bağlamayı korur
            }
            finally
            {
                _writing = false;
            }
        }
        RaiseEvent(new RoutedEventArgs(UserChangedEvent, this));
    }

    private void OnValueChanged(TimeSpan value)
    {
        if (_writing) return;
        Write(value);
    }

    private void Write(TimeSpan value)
    {
        _writing = true;
        try
        {
            long total = Math.Max(0, (long)Math.Floor(value.TotalSeconds));
            long h = Math.Min(total / 3600, _maxHours);
            _hours.Text = h.ToString("00", CultureInfo.InvariantCulture);
            _minutes.Text = (total / 60 % 60).ToString("00", CultureInfo.InvariantCulture);
            _seconds.Text = (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }
        finally
        {
            _writing = false;
        }
    }

    /// <summary>Derece (tam saniye; kesirli saniye 0). Atama kutuları günceller, kullanıcı olayı yükseltmez.</summary>
    public TimeSpan Value
    {
        get => (TimeSpan)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Kullanıcı kutulardan birine yazdı (temizlenince false).</summary>
    public bool IsEdited { get; private set; }

    /// <summary>0 : 0 : 0'a döner ve "girilmedi" durumuna geçer.</summary>
    public void Clear() => Reset(TimeSpan.Zero);

    /// <summary>Kutulara değeri yazar (kutularda geçersiz metin olsa bile) ve "girilmedi" durumuna geçer; kullanıcı olayı yükselmez.</summary>
    public void Reset(TimeSpan value)
    {
        Write(value);
        IsEdited = false;
        _writing = true;
        try
        {
            SetCurrentValue(ValueProperty, TimeSpan.FromSeconds(Math.Max(0, Math.Floor(value.TotalSeconds))));
        }
        finally
        {
            _writing = false;
        }
    }

    /// <summary>Kutular → derece; hatalıysa hangi kutunun neden kabul edilmediği.</summary>
    public bool TryGetValue(out TimeSpan value, out string? error)
    {
        bool ok = DurationInput.TryCombine(_hours.Text, _minutes.Text, _seconds.Text, _maxHours, out int seconds, out error);
        value = TimeSpan.FromSeconds(seconds);
        return ok;
    }

    /// <summary>Derecenin metni "SS:dd:ss" (ör. 02:50:03); geçersizse ham kutu metinleri.</summary>
    public string DegreeText => TryGetValue(out var v, out string? _) ? RaceDegree.Text(v) : RawText;

    /// <summary>Değişiklik denetimi için ham kutucuk metinleri.</summary>
    public string RawText => $"{_hours.Text.Trim()}:{_minutes.Text.Trim()}:{_seconds.Text.Trim()}";

    /// <summary>Tanılama: kutucuklara klavyeden yazılmış gibi metin yazar (kullanıcı değişikliği sayılır; süzgeç programın yazmasında çalışmaz).</summary>
    internal void SetParts(string hours, string minutes, string seconds)
    {
        _hours.Text = hours;
        _minutes.Text = minutes;
        _seconds.Text = seconds;
    }

    internal (string Hours, string Minutes, string Seconds) Parts => (_hours.Text, _minutes.Text, _seconds.Text);
    internal IReadOnlyList<TextBox> PartBoxes => [_hours, _minutes, _seconds];
    internal static bool AcceptsForDiagnostics(TextBox box, string input, int max) => Accepts(box, input, max);
}

/// <summary>Revizyon 76: tablo satırı için etiketsiz, dar <see cref="DegreeBoxes"/> (başlık sütunda: "SAAT : DAKİKA : SANİYE").</summary>
public sealed class CompactDegreeBoxes : DegreeBoxes
{
    public CompactDegreeBoxes() : base(DurationInput.MaxDegreeHours, 44, showLabels: false) { }
}
