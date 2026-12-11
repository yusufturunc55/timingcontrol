namespace Timing.Clock;

/// <summary>Revizyon 63: "Zamanı Eşitle" sonucu. <see cref="Done"/> yalnızca setdate gönderildi, reader yanıtladı VE yeniden ölçümde fark tolerans içinde.</summary>
/// <param name="ReferenceVerified">Eşitleme NTP ile doğrulanmış referansa göre yapıldı (false = bilgisayar saati, NTP doğrulanmadı).</param>
/// <param name="Changed">Revizyon 65: reader saati değiştirildi (false = güvenilir ölçümle zaten hedef aralıkta; setdate gönderilmedi).</param>
/// <param name="Duration">Revizyon 65: toplam eşitleme süresi (Eşitle'den sonuca; onay penceresi hariç).</param>
/// <param name="Queries">Revizyon 65: reader'a gönderilen saat komutu sayısı (getdate + setdate; help hariç).</param>
/// <param name="TargetMet">Revizyon 65: |fark| + belirsizlik ≤ hedef (50 ms).</param>
/// <param name="Phases">Revizyon 65: aşama süreleri metni (ölçüm, bekleme, setdate, doğrulama).</param>
public sealed record ReaderClockSyncResult(bool Done, string Message, bool ReferenceVerified, TimeSpan? DriftBefore, TimeSpan? DriftAfter,
    TimeSpan? UncertaintyAfter, IReadOnlyList<string> Commands, IReadOnlyList<string> Replies, ReaderControlReport? Before, ReaderControlReport? After,
    bool Changed = false, TimeSpan? Duration = null, int Queries = 0, TimeSpan? UncertaintyBefore = null, bool TargetMet = false, string Phases = "",
    int SetDates = 0, TimeSpan? ApplyDelay = null, string Protocol = ReaderClockSynchronizer.ProtocolText);
