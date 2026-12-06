namespace Timing.Storage;

/// <summary>Yarış başka bir YBT örneğinde (ya da başka bir programda) açık olduğu için açılamadı.</summary>
public sealed class RaceLockedException(string message, Exception inner) : IOException(message, inner);

/// <summary>
/// Revizyon 49 (denetim bulgusu): aynı yarışın iki program örneğinde aynı anda açılmasını engelleyen yarış kilidi. Yarış dosyasının yanında
/// <c>&lt;dosya&gt;.kilit</c> PAYLAŞIMSIZ açık tutulur; ikinci örnek dosyayı açamaz ve yarışı açmaz. Önceden iki örnek aynı YBT.db'ye birlikte
/// ReaderData tarayıp / aynı reader'a bağlanıp aynı ham satırları iki kez ekleyebiliyordu (ham okumalar silinemediği için kalıcı mükerrer).
/// Kilit dosyası kapanışta silinir; program çökerse Windows tutamacı kapatır ve kilit kendiliğinden kalkar (bayat kilit kalmaz).
/// </summary>
public sealed class RaceLock : IDisposable
{
    /// <summary>Kilit dosyasının uzantısı (yarış dosyası adına eklenir; klasör kopyalamada atlanır).</summary>
    public const string Extension = ".kilit";

    private FileStream? _stream;

    private RaceLock(FileStream stream) => _stream = stream;

    public static string PathFor(string racePath) => Path.GetFullPath(racePath) + Extension;

    /// <summary>Yarışın kilidini alır; başka bir örnek tutuyorsa <see cref="RaceLockedException"/>.</summary>
    public static RaceLock Acquire(string racePath)
    {
        string path = PathFor(racePath);
        try
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            stream.SetLength(0);
            using (var w = new StreamWriter(stream, leaveOpen: true))
            {
                w.WriteLine($"YBT yarış kilidi · bilgisayar {Environment.MachineName} · süreç {Environment.ProcessId} · {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
            }
            stream.Flush(true);
            return new RaceLock(stream);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            throw new RaceLockedException(
                $"Bu yarış şu anda başka bir YBT penceresinde (ya da başka bir programda) açık: {Path.GetFullPath(racePath)}. " +
                "Aynı yarış iki yerde birlikte açılırsa aynı okumalar iki kez kaydedilebilir; önce diğer pencereyi kapatın.", ex);
        }
    }

    /// <summary>Yalnızca "dosya başka bir süreçte açık" hatası kilit sayılır (klasör yok / yetki yok gibi hatalar kendi türüyle iletilir).</summary>
    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION

    public void Dispose()
    {
        _stream?.Dispose();
        _stream = null;
    }
}
