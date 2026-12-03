namespace Timing.Protocol;

/// <summary>Verinin kaynağı. Kayıt anında belirlenir, sonradan değiştirilemez.</summary>
public enum DataClass
{
    /// <summary>Gerçek reader cihazından TCP ile alınan veri.</summary>
    Real,
    /// <summary>Yazılım içi simülatörün ürettiği veri.</summary>
    Sim,
}

public enum RecordKind
{
    /// <summary>"aa" başlıklı chip okuma kaydı.</summary>
    TagRead,
    /// <summary>"ab" başlıklı reader rapor/yanıt çerçevesi (ör. saat kaydı).</summary>
    ReaderReport,
    /// <summary>Tanınmayan ya da biçimi bozuk satır. Ham hali yine de saklanır.</summary>
    Unknown,
}

/// <summary>
/// Çözümlenmiş chip okuması. Alan konumları IPICO Reader Serial Protocol v1.00 §1.1.1'e göredir.
/// </summary>
/// <param name="ReaderId">2–3. karakterler.</param>
/// <param name="TagId">4–15. karakterler, satırdaki haliyle (12 hex karakter).</param>
/// <param name="CounterI">16–17. karakterler. Dokümanda "I kanal sayacı"; Elite'deki anlamı sahada doğrulanmadı.</param>
/// <param name="CounterQ">18–19. karakterler. Dokümanda "Q kanal sayacı"; Elite'deki anlamı sahada doğrulanmadı.</param>
/// <param name="ReaderTime">Reader'ın kendi saati (saat dilimi bilgisi yok, Kind = Unspecified). Yüzyıl 2000 varsayılır.</param>
/// <param name="SeenFlag">Satır sonunda varsa "FS" veya "LS", yoksa null.</param>
public sealed record TagRead(
    byte ReaderId,
    string TagId,
    byte CounterI,
    byte CounterQ,
    DateTime ReaderTime,
    string? SeenFlag);

/// <param name="Raw">Satırın alındığı haliyle tamamı (satır sonu karakterleri hariç).</param>
/// <param name="LrcOk">Sağlama toplamı doğru mu. Unknown kayıtlarda her zaman false.</param>
/// <param name="Tag">Yalnızca TagRead türünde dolu.</param>
/// <param name="Note">Tanınmama nedeni ya da ek açıklama.</param>
public sealed record ParsedLine(string Raw, RecordKind Kind, bool LrcOk, TagRead? Tag, string? Note);
