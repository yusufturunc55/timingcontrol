namespace Timing.Desktop;

/// <summary>
/// Revizyon 63: başarılı ve yeniden ölçümle doğrulanmış reader saat eşitlemesinden sonra sesli bildirim. IPICO Elite kılavuzu 2.4 ve Developers
/// Guide 2.3.2 dahili buzzer'ı yalnızca okuma / pil / ayar bildirimi olarak anlatır; uzaktan buzzer komutu BELGELENMEMİŞTİR → reader'a hiçbir
/// komut gönderilmez, iki kısa bip BİLGİSAYARDAN çalınır (her eşitlenen reader için ayrı). Arayüzü bekletmez.
/// </summary>
public static class ClockSyncSound
{
    /// <summary>Reader'ın dahili buzzer'ı uzaktan çalınamaz (belgelenmiş komut yok).</summary>
    public const bool ReaderBuzzerSupported = false;

    /// <summary>Tanılama / test: gerçek ses yerine çağrılır (null = gerçek bip).</summary>
    internal static Action<string>? Override { get; set; }

    /// <summary>Bu oturumda çalınan bildirim sayısı (tanılama).</summary>
    internal static int PlayedCount;

    public static void PlaySuccess(string readerName)
    {
        Interlocked.Increment(ref PlayedCount);
        if (Override is { } o)
        {
            o(readerName);
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                Console.Beep(1760, 120);
                Thread.Sleep(110);
                Console.Beep(1760, 120);
            }
            catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or ArgumentOutOfRangeException)
            {
                // Ses aygıtı yoksa bildirim çalınamaz; eşitleme sonucu ekranda zaten gösterilir.
                System.Media.SystemSounds.Asterisk.Play();
            }
        });
    }
}
