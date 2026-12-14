using Timing.Clock;

namespace Timing.App;

/// <summary>Revizyon 79: reader kartının bağlantı kaynağı (gösterim; bağlantı davranışını değiştirmez).</summary>
public enum ReaderCardOrigin
{
    /// <summary>Ana makineye (bu programın çalıştığı bilgisayar) doğrudan bağlı reader.</summary>
    MainMachine,
    /// <summary>Merkezi envanterdeki saha bilgisayarına (YBT Agent) atanmış reader.</summary>
    FieldAgent,
    /// <summary>Elle girilmiş saha bilgisayarına atanmış reader (merkezi kaydı yok).</summary>
    FieldComputer,
    /// <summary>Simülasyon reader'ı (gerçek cihaz değil).</summary>
    Simulation,
}

/// <summary>
/// Revizyon 79: Tüm Reader Dashboard kartı — yalnızca mevcut çalışma durumundan okunur (yeni bağlantı açılmaz, cihaza komut gönderilmez).
/// Kaynağı olmayan bilgi null'dur ve "—" gösterilir (uydurulmaz).
/// </summary>
/// <param name="TotalReads">Bu bilgisayarın kaydettiği ham chip okuması; uzak (Agent) reader'ın verisi bu bilgisayara gelmiyorsa null.</param>
/// <param name="ReadsLastMinute">Son 60 sn'de kaydedilen okuma (pencere açıldıktan sonraki örneklerden); <see cref="MinuteCoverage"/> kadar süreyi kapsar.</param>
/// <param name="Transferred">Merkezi sunucuya aktarılan chip verisi — chip aktarımı henüz yok: her zaman null.</param>
/// <param name="PendingTransfer">Aktarılmayı bekleyen chip verisi — chip aktarımı henüz yok: her zaman null.</param>
/// <param name="CanSync">Zamanı Eşitle düğmesi gösterilir: bu bilgisayar reader'a bağlı, saat eşit değil / doğrulanmadı, yarış güvenliği izin veriyor.</param>
public sealed record ReaderCard(
    int ReaderId,
    string Name,
    string PointName,
    string Races,
    string ComputerName,
    string? Ip,
    ReaderCardOrigin Origin,
    ReaderLight Light,
    bool LocallyConnected,
    DateTime? ReaderClockNow,
    DateTime? NtpNow,
    string ClockText,
    long? TotalReads,
    string? LastChip,
    DateTime? LastChipReaderTime,
    DateTime? LastChipPcUtc,
    long? ReadsLastMinute,
    TimeSpan MinuteCoverage,
    long? Transferred,
    long? PendingTransfer,
    bool CanSync,
    string? SyncBlocker);

/// <summary>Revizyon 79: üst özet. Bağlı = kırmızı + yeşil, hazır = yeşil, eşitleme gereken = kırmızı, bağlı olmayan = siyah (READER RENK STANDARDI).</summary>
public sealed record ReaderDashboardSummary(int Total, int Connected, int Ready, int NeedsSync, int NotConnected, long TotalReads, long? PendingTransfer, int FileSources)
{
    public static ReaderDashboardSummary Of(IReadOnlyList<ReaderCard> cards, int fileSources) => new(
        cards.Count,
        cards.Count(c => c.Light.Color != ReaderLightColor.Black),
        cards.Count(c => c.Light.Color == ReaderLightColor.Green),
        cards.Count(c => c.Light.Color == ReaderLightColor.Red),
        cards.Count(c => c.Light.Color == ReaderLightColor.Black),
        cards.Sum(c => c.TotalReads ?? 0),
        cards.Any(c => c.PendingTransfer is not null) ? cards.Sum(c => c.PendingTransfer ?? 0) : null,
        fileSources);
}

public sealed record ReaderDashboardSnapshot(IReadOnlyList<ReaderCard> Cards, ReaderDashboardSummary Summary, DateTime TakenUtc);

/// <summary>
/// Revizyon 79: reader başına "son 1 dakikada" okuma sayısı — veritabanı sorgusu yerine reader sayacının (<see cref="ReaderRuntime.TagReads"/>)
/// örneklerinden hesaplanır (veri toplama yavaşlamaz). Pencere açıldıktan sonra 60 sn dolana kadar kapsanan süre ayrıca bildirilir.
/// </summary>
public sealed class ReaderRateTracker
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Dictionary<int, Queue<(DateTime Utc, long Count)>> _samples = [];

    /// <summary>Yeni örnek ekler; son 60 sn'deki artışı ve örneklerin kapsadığı süreyi döner. Sayaç azalırsa (yeniden sayım) geçmiş sıfırlanır.</summary>
    public (long Reads, TimeSpan Coverage) Observe(int readerId, long count, DateTime utc)
    {
        if (!_samples.TryGetValue(readerId, out var q)) _samples[readerId] = q = new Queue<(DateTime, long)>();
        if (q.Count > 0 && (count < q.Last().Count || utc < q.Last().Utc)) q.Clear();
        q.Enqueue((utc, count));
        // En eski örnek, pencerenin başına en yakın (pencere içinde ya da hemen öncesinde) örnek kalır.
        while (q.Count > 1 && utc - q.ElementAt(1).Utc >= Window) q.Dequeue();
        var first = q.Peek();
        var coverage = utc - first.Utc;
        return (count - first.Count, coverage > Window ? Window : coverage);
    }

    public void Reset() => _samples.Clear();

    /// <summary>Artık listede olmayan reader'ların örneklerini atar.</summary>
    public void Keep(IEnumerable<int> readerIds)
    {
        var keep = readerIds.ToHashSet();
        foreach (int id in _samples.Keys.Where(k => !keep.Contains(k)).ToList()) _samples.Remove(id);
    }
}

/// <summary>
/// Revizyon 79: kart yerleşimi (saf hesap; test edilir). Bütün kartları pencereye sığdıran en büyük kart boyutu seçilir; kartlar en küçük
/// okunur boyuttan küçülecekse sütun sayısı genişliğe göre seçilir ve dikey kaydırma kullanılır. Reader sayısı sabit değildir.
/// </summary>
public static class ReaderCardLayout
{
    public const double MinWidth = 250, MinHeight = 190, MaxWidth = 520, Aspect = 1.35, Gap = 10;

    public sealed record Result(int Columns, int Rows, double CardWidth, double CardHeight, bool Scroll);

    public static Result Decide(int count, double width, double height)
    {
        if (count <= 0 || width <= 0 || height <= 0) return new(1, 0, MinWidth, MinHeight, false);
        Result? best = null;
        for (int cols = 1; cols <= count; cols++)
        {
            int rows = (count + cols - 1) / cols;
            double w = (width - Gap * (cols - 1)) / cols;
            double h = (height - Gap * (rows - 1)) / rows;
            if (w < MinWidth) break;
            // Kart oranı korunur: genişlik ya da yükseklik sınırlar.
            double cw = Math.Min(Math.Min(w, h * Aspect), MaxWidth);
            double ch = cw / Aspect;
            if (ch < MinHeight) continue;
            if (best is null || cw > best.CardWidth) best = new(cols, rows, cw, ch, false);
        }
        if (best is not null) return best;
        // Sığmıyor: genişliğe göre en çok sütun, en küçük okunur boyut, dikey kaydırma.
        int c = Math.Max(1, (int)Math.Floor((width + Gap) / (MinWidth + Gap)));
        c = Math.Min(c, count);
        double cardW = Math.Min((width - Gap * (c - 1)) / c, MaxWidth);
        if (cardW < MinWidth) cardW = MinWidth;
        double cardH = Math.Max(MinHeight, cardW / Aspect);
        return new(c, (count + c - 1) / c, cardW, cardH, true);
    }
}
