namespace Timing.Clock;

/// <summary>
/// Revizyon 71: READER RENK STANDARDI — YBT'nin bütün uygulamalarında (YBT.exe, YBT Client, YBT Agent, Web Admin) reader durumu YALNIZCA bu üç renkle
/// gösterilir. Sıra önemlidir: küçük değer = daha kötü durum.
/// </summary>
public enum ReaderLightColor
{
    /// <summary>SİYAH: reader bağlı değil / bağlantı doğrulanmadı / güncel durum bilinmiyor.</summary>
    Black = 0,
    /// <summary>KIRMIZI: reader bağlı ancak zamanı eşit değil ya da doğrulanmadı.</summary>
    Red = 1,
    /// <summary>YEŞİL: reader bağlı ve zamanı doğrulanmış şekilde eşit.</summary>
    Green = 2,
}

public sealed record ReaderLight(ReaderLightColor Color, string Text, string Detail);

/// <summary>
/// Revizyon 71: reader durum renginin TEK karar yeri (bu dosya YBT.Server'a da bağlantı olarak derlenir). Ekranlar kendi renk mantığını yazmaz.
/// </summary>
public static class ReaderStatusStandard
{
    public const string BlackHex = "#000000";
    public const string RedHex = "#E5383B";
    public const string GreenHex = "#2EAF5B";

    /// <summary>Siyah durum koyu zeminde kaybolmasın diye ince açık çerçeve.</summary>
    public const string OutlineHex = "#E6E6E6";

    /// <param name="connected">Reader'a doğrulanmış, AÇIK bağlantı var (bağlanıyor / bilinmiyor = false).</param>
    /// <param name="clockVerified">Güncel ölçümde saat farkı + belirsizlik, güvenilir referansa göre tolerans içinde.</param>
    public static ReaderLightColor Decide(bool connected, bool clockVerified) =>
        !connected ? ReaderLightColor.Black : clockVerified ? ReaderLightColor.Green : ReaderLightColor.Red;

    /// <summary>Uzaktan bildirilen durum: bildirim güncel değilse (süresi dolduysa) eski yeşil / kırmızı GÖSTERİLMEZ — siyah.</summary>
    public static ReaderLightColor FromRemote(bool fresh, bool connected, bool clockVerified) => Decide(fresh && connected, clockVerified);

    /// <summary>Birden çok reader'ın ortak göstergesi: en kötü durum (biri siyahsa siyah, biri kırmızıysa kırmızı). Reader yoksa siyah.</summary>
    public static ReaderLightColor Worst(IEnumerable<ReaderLightColor> colors)
    {
        ReaderLightColor? worst = null;
        foreach (var c in colors) worst = worst is { } w && w <= c ? w : c;
        return worst ?? ReaderLightColor.Black;
    }

    public static string Code(ReaderLightColor c) => c switch { ReaderLightColor.Green => "green", ReaderLightColor.Red => "red", _ => "black" };

    /// <summary>Bilinmeyen kod siyah sayılır (doğrulanmamış durum yeşil / kırmızı gösterilmez).</summary>
    public static ReaderLightColor Parse(string? code) => code switch { "green" => ReaderLightColor.Green, "red" => ReaderLightColor.Red, _ => ReaderLightColor.Black };

    public static string Hex(ReaderLightColor c) => c switch { ReaderLightColor.Green => GreenHex, ReaderLightColor.Red => RedHex, _ => BlackHex };

    public static string Name(ReaderLightColor c) => c switch
    {
        ReaderLightColor.Green => "Bağlı · saat doğru",
        ReaderLightColor.Red => "Bağlı · saat eşit değil / doğrulanmadı",
        _ => "Bağlı değil",
    };
}
