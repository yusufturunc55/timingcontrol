using Timing.App;

namespace Timing.Desktop;

/// <summary>
/// Revizyon 42 — "En Kısa Geçerli Derece" girişi: Saat / Dakika / Saniye kutucukları (Yeni Parkur Mesafesi, Mesafe Düzenle ve
/// Yarış Kurulum Sihirbazı aynı denetimi kullanır). Saniyeye çevirme <see cref="DurationInput"/>'ta; saklanan değer saniyedir.
/// 00:00:00 = kontrol kapalı. Revizyon 76: ortak <see cref="DegreeBoxes"/> bileşeninin üzerine kurulu (aynı görünüm, rakam süzgeci, TAB);
/// saat sınırı 99 (önceki davranış).
/// </summary>
internal sealed class DurationBoxes : DegreeBoxes
{
    public DurationBoxes(int totalSeconds = 0, double boxWidth = double.NaN) : base(DurationInput.MaxHours, boxWidth)
    {
        ToolTip = "Saat / Dakika / Saniye — 00:00:00 = kontrol kapalı. Kısa mesafede saati 0 bırakın.";
        Seconds = totalSeconds;
    }

    /// <summary>Kutucuklara saniye değeri yazar (iki haneli: 00 05 30).</summary>
    public int Seconds
    {
        set => Reset(TimeSpan.FromSeconds(Math.Max(0, value)));
    }

    /// <summary>Kutucuklar → saniye; hatalıysa kullanıcıya gösterilecek ileti.</summary>
    public bool TryGetSeconds(out int seconds, out string? error)
    {
        bool ok = TryGetValue(out var v, out error);
        seconds = (int)v.TotalSeconds;
        return ok;
    }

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
}
