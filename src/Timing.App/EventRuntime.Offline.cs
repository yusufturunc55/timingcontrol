using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 15-B: sonradan içe aktarılan geçiş dosyasının sonucu.</summary>
/// <param name="Lines">Dosyadaki boş olmayan satır sayısı.</param>
/// <param name="Added">Yarış dosyasına eklenen yeni ham chip satırı.</param>
/// <param name="Duplicates">Bu reader için zaten kayıtlı (ya da dosyada iki kez geçen) satır; eklenmedi.</param>
/// <param name="Skipped">Chip okuma satırı olmayan satır (başlık, boş alan, tanınmayan biçim); eklenmedi.</param>
/// <param name="BadLrc">Eklenen ama LRC denetimi tutmayan satır (ham olarak saklanır, sonuca girmez).</param>
/// <param name="Unknown">Hiçbir sporcuya ait olmayan chip okuması (Bilinmeyen Chip).</param>
public sealed record PassFileImportResult(int Lines, int Added, int Duplicates, int Skipped, int BadLrc, int Unknown,
    DateTime? FirstTime, DateTime? LastTime, PassImport Record, IReadOnlyList<string> Warnings);

public sealed partial class EventRuntime
{
    private readonly ClockSyncTracker _clock = new();
    private readonly Dictionary<int, ClockState> _clockWarned = [];

    // ---------------- çevrimdışı geçiş dosyaları ----------------

    /// <summary>
    /// Revizyon 15-B: bir reader'ın sonradan getirilen geçiş dosyasını (ör. internetsiz Start noktasındaki reader / saha bilgisayarı
    /// kaydı) içe aktarır. Kabul edilen biçimler: satır başına IPICO ham satırı ("aa…") ya da bu programın "Ham okumaları dışa aktar"
    /// CSV dosyası (ham satır sütunundan). Reader'ın özgün geçiş zamanları olduğu gibi saklanır; ham satır değiştirilmez.
    /// Bu reader için aynı ham satır zaten kayıtlıysa tekrar eklenmez (aynı dosya iki kez yüklense de mükerrer sonuç oluşmaz).
    /// Okumalar geliş sırasına bakılmadan geçiş zamanlarına göre hesaba girer; Mat Time, F.Lap ve ara süreler kendiliğinden güncellenir.
    /// </summary>
    public PassFileImportResult ImportPassFile(string path, int readerId, IProgress<int>? progress = null)
    {
        EnsureWritable();
        var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId)?.Config
            ?? throw new ArgumentException("Reader bulunamadı.");
        var point = Engine.Points.FirstOrDefault(p => p.Id == reader.PointId)
            ?? throw new ArgumentException($"\"{reader.Name}\" bir zaman noktasına (Start / TP / Finish) atanmamış. Önce Reader Yönetimi'nden nokta atayın.");

        var (lines, sha) = ReadPassFileLines(path);
        var result = ImportPassLines(lines, reader, point, path, sha, Db.GetTagLinesForReader(readerId), progress);
        RecalculateNow();
        progress?.Report(100);
        return result;
    }

    /// <summary>Dosyayı yalnızca okur (değiştirmez): boş olmayan satırlar ve dosyanın SHA-256 özeti.</summary>
    private static (List<string> Lines, string Sha) ReadPassFileLines(string path)
    {
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var ms = new MemoryStream())
        {
            stream.CopyTo(ms);
            bytes = ms.ToArray();
        }
        string sha = Convert.ToHexString(SHA256.HashData(bytes));
        var lines = new List<string>();
        using (var sr = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            while (sr.ReadLine() is { } line)
            {
                if (line.Trim().Length > 0) lines.Add(line);
            }
        }
        return (lines, sha);
    }

    /// <summary>
    /// Ortak içe aktarma çekirdeği: satırlardaki chip okumalarını <paramref name="reader"/> altına ham olarak ekler. <paramref name="existing"/>
    /// içindeki ham satırlar (ve dosyada ikinci kez geçenler) mükerrer sayılır, eklenmez; küme eklenenlerle güncellenir. Sonuç yeniden
    /// hesaplanmaz (çağıran <see cref="RecalculateNow"/> yapar).
    /// </summary>
    private PassFileImportResult ImportPassLines(IReadOnlyList<string> lines, ReaderConfig reader, TimingPoint point, string path, string sha,
        HashSet<string> existing, IProgress<int>? progress)
    {
        int readerId = reader.Id;
        var session = Guid.NewGuid();
        var nowUtc = DateTime.UtcNow;
        var rows = new List<RawRead>();
        int duplicates = 0, skipped = 0, badLrc = 0;
        DateTime? first = null, last = null;
        for (int i = 0; i < lines.Count; i++)
        {
            if (FindTagLine(lines[i]) is not { } p)
            {
                skipped++;
                continue;
            }
            if (!existing.Add(p.Raw))
            {
                duplicates++;
                continue;
            }
            if (!p.LrcOk) badLrc++;
            rows.Add(new RawRead(readerId, session, p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId.ToLowerInvariant(), p.Tag.ReaderTime, p.Tag.SeenFlag, nowUtc, 0));
            if (p.LrcOk)
            {
                if (first is null || p.Tag.ReaderTime < first) first = p.Tag.ReaderTime;
                if (last is null || p.Tag.ReaderTime > last) last = p.Tag.ReaderTime;
            }
            if ((i & 1023) == 0) progress?.Report(i * 60 / Math.Max(1, lines.Count));
        }

        int unknown = 0;
        lock (_applyGate)
        {
            for (int i = 0; i < rows.Count; i += 5000) Db.AppendReads(rows.GetRange(i, Math.Min(5000, rows.Count - i)));
            progress?.Report(80);
            int pointId = _readerPoint.GetValueOrDefault(readerId, reader.PointId);
            foreach (var row in rows)
            {
                if (!row.LrcOk || row.TagId is null || row.ReaderTime is not DateTime t) continue;
                if (!Engine.ApplyRead(row.TagId, pointId, t)) unknown++;
            }
        }

        var warnings = new List<string>();
        if (rows.Count == 0 && duplicates > 0) warnings.Add("Dosyadaki tüm okumalar bu reader için zaten kayıtlı; yeni kayıt eklenmedi.");
        if (skipped > 0) warnings.Add($"{skipped} satır chip okuması değil (başlık ya da tanınmayan biçim); eklenmedi.");
        if (badLrc > 0) warnings.Add($"{badLrc} satırın LRC denetimi tutmuyor; ham olarak saklandı, sonuca girmedi.");
        if (unknown > 0) warnings.Add($"{unknown} okuma hiçbir sporcuya ait değil (Bilinmeyen Chip).");
        if (first is DateTime f0 && last is DateTime l0)
        {
            var guns = Engine.Races.Where(r => r.GunTime is not null).Select(r => r.GunTime!.Value).ToList();
            if (guns.Count > 0 && guns.All(g => l0 < g.AddHours(-12) || f0 > g.AddDays(1)))
            {
                warnings.Add($"Dosyadaki zamanlar ({TimeFormat.DateClock(f0)} – {TimeFormat.DateClock(l0)}) hiçbir resmi start zamanına yakın değil. Reader saatini / tarihini kontrol edin; zamanlar değiştirilmedi.");
            }
        }
        var clock = GetClockStatus(readerId);
        if (clock.NeedsWarning)
        {
            warnings.Add($"\"{reader.Name}\" saati doğrulanmadı ({clock.Source}). Saat farkı Saat Senkronizasyonu penceresinden elle kaydedilebilir.");
        }

        var record = Db.SavePassImport(new PassImport(0, readerId, point.Id, Path.GetFileName(path), path, sha, nowUtc,
            lines.Count, rows.Count, duplicates, skipped, string.Join(" | ", warnings)));
        _log.Info($"GEÇİŞ DOSYASI İÇE AKTARILDI: {Path.GetFileName(path)} → {reader.Name} ({point.Name}). Satır {lines.Count}, eklenen {rows.Count}, " +
                  $"mükerrer {duplicates}, atlanan {skipped}, LRC hatalı {badLrc}, bilinmeyen chip {unknown}. SHA-256 {sha}.");
        foreach (var w in warnings) _log.Warn("Geçiş dosyası: " + w, path);
        return new PassFileImportResult(lines.Count, rows.Count, duplicates, skipped, badLrc, unknown, first, last, record, warnings);
    }

    /// <summary>Satırdaki IPICO chip okumasını bulur: satırın kendisi ya da CSV / sekme ile ayrılmış alanlarından biri. Yoksa null.</summary>
    internal static ParsedLine? FindTagLine(string line)
    {
        var whole = IpicoLineParser.Parse(line.Trim().Trim('"'));
        if (whole.Kind == RecordKind.TagRead && whole.Tag is not null) return whole;
        foreach (char delimiter in new[] { ';', ',', '\t' })
        {
            if (!line.Contains(delimiter)) continue;
            foreach (string field in Csv.Split(line, delimiter))
            {
                string f = field.Trim().Trim('"');
                if (!f.StartsWith("aa", StringComparison.Ordinal)) continue;
                var p = IpicoLineParser.Parse(f);
                if (p.Kind == RecordKind.TagRead && p.Tag is not null) return p;
            }
        }
        return null;
    }

    // ---------------- saat senkronizasyonu ----------------

    /// <summary>Canlı chip okumasında reader saatini bilgisayar saatiyle karşılaştırmak için örnek kaydeder (simülasyonda yapılmaz).</summary>
    private void ObserveClock(int readerId, DateTime readerTime, DateTime pcReceivedUtc)
    {
        if (DataClass == DataClass.Sim) return;
        _clock.Observe(readerId, readerTime, pcReceivedUtc.ToLocalTime());
    }

    /// <summary>Reader'ın saat durumu (canlı ölçüm, son elle doğrulama ya da doğrulanmadı).</summary>
    public ReaderClockStatus GetClockStatus(int readerId)
    {
        string name = Readers.FirstOrDefault(r => r.Config.Id == readerId)?.Config.Name ?? readerId.ToString(CultureInfo.InvariantCulture);
        var last = Db.GetClockChecks().LastOrDefault(c => c.ReaderId == readerId);
        return Readers.FirstOrDefault(r => r.Config.Id == readerId) is { } reader
            ? StatusFor(reader, last)
            : ClockSyncTracker.Evaluate(readerId, name, _clock.Estimate(readerId), last, DataClass == DataClass.Sim, ClockTolerance);
    }

    public IReadOnlyList<ReaderClockStatus> GetClockStatuses()
    {
        var checks = Db.GetClockChecks();
        return [.. Readers.Select(r => StatusFor(r, checks.LastOrDefault(c => c.ReaderId == r.Config.Id)))];
    }

    /// <summary>
    /// Revizyon 103: reader saat durumu ORTAK karardan (<see cref="GetReaderClock"/> → <see cref="Timing.Clock.ReaderClockMath.VerdictOf"/>): taze
    /// doğrudan ölçüm (getdate) önce, NTP referansıyla; canlı chip tahmini bilgisayar (Windows) saatine göre DEĞİL. "Saat farkı" (Drift) yalnızca
    /// karar <c>NotEqual</c> iken; sınırda / referanssız / gecikmeden ayrılamayan ölçüm "doğrulanmadı". Ölçüm yoksa son elle doğrulama (eski kural).
    /// </summary>
    private ReaderClockStatus StatusFor(ReaderRuntime reader, ClockCheck? last)
    {
        var c = reader.Config;
        bool sim = DataClass == DataClass.Sim;
        var measured = _clock.Estimate(c.Id);
        if (!sim)
        {
            var report = GetReaderClock(reader);
            if (report.ReaderVsPc is not null)
            {
                var state = report.Verdict switch
                {
                    Timing.Clock.ClockVerdict.Equal => ClockState.Verified,
                    Timing.Clock.ClockVerdict.NotEqual => ClockState.Drift,
                    _ => ClockState.Unverified,
                };
                string source = (report.Direct ? "Doğrudan ölçüm (getdate)" : $"Canlı chip tahmini ({report.Samples} okuma)") +
                                (report.ReferenceVerified ? ", NTP referansıyla" : ", NTP referansı yok");
                return new ReaderClockStatus(c.Id, c.Name, state, report.Drift ?? report.ReaderVsPc, report.Samples, source, last);
            }
        }
        return ClockSyncTracker.Evaluate(c.Id, c.Name, (measured.Samples, null), last, sim, ClockTolerance);
    }

    /// <summary>
    /// Revizyon 103: saat farkının bileşenleri AYRI — Windows saati − NTP, reader − NTP (belirsizlikle, kaynağıyla) ve canlı chip paketinin en
    /// küçük aktarım gecikmesi (yalnızca doğrudan ölçüm ile chip tahmini birlikte varsa: gecikme = paketin bilgisayara ulaşma − reader zamanı
    /// + reader − bilgisayar). Yalnızca okur; reader'a komut göndermez, okuma zamanlarını değiştirmez.
    /// </summary>
    public ReaderClockBreakdown GetClockBreakdown(ReaderRuntime reader)
    {
        var report = GetReaderClock(reader);
        var (samples, passive) = _clock.Estimate(reader.Config.Id);
        TimeSpan? latency = report.Direct && report.ReaderVsPc is TimeSpan direct && passive is TimeSpan p ? direct - p : null;
        return new ReaderClockBreakdown(report.PcVsReference, report.Drift, report.Uncertainty, report.Direct, latency, samples, report.Verdict, report.Reason);
    }

    /// <summary>
    /// Reader saatinin elle doğrulamasını kaydeder (ör. saha bilgisayarında reader saati referans saatle karşılaştırıldı).
    /// Okuma zamanları DEĞİŞTİRİLMEZ; kayıt yalnızca uyarıyı kaldırmak / farkı belgelemek içindir.
    /// </summary>
    public ClockCheck AddClockCheck(int readerId, TimeSpan offset, string method, string note)
    {
        EnsureWritable();
        var reader = Readers.FirstOrDefault(r => r.Config.Id == readerId)?.Config ?? throw new ArgumentException("Reader bulunamadı.");
        if (offset.Duration() > TimeSpan.FromHours(48)) throw new ArgumentException("Saat farkı ±48 saati geçemez.");
        if (string.IsNullOrWhiteSpace(method)) throw new ArgumentException("Doğrulama yöntemi boş olamaz.");
        var check = Db.AddClockCheck(new ClockCheck(0, readerId, DateTime.UtcNow, (long)Math.Round(offset.TotalMilliseconds), method.Trim(), note.Trim()));
        string text = $"SAAT DOĞRULAMASI: {reader.Name} fark {ClockSyncTracker.OffsetText(offset)} ({check.Method}). Not: {check.Note}. Okuma zamanları değiştirilmedi.";
        if (offset.Duration() > ClockTolerance) _log.Warn(text);
        else _log.Info(text);
        StructureChanged?.Invoke();
        return check;
    }

    /// <summary>
    /// Durum değiştiğinde bir kez Sistem Uyarıları'na kayıt yazar. Revizyon 103: karar ORTAK kuraldan (<see cref="StatusFor"/>) — "SAAT FARKI"
    /// uyarısı yalnızca reader saati NTP referansına göre doğrulanmış şekilde eşit DEĞİLSE; Windows saat farkı ve paket gecikmesi saat farkı sayılmaz.
    /// </summary>
    private void CheckClockDrift()
    {
        if (DataClass == DataClass.Sim) return;
        foreach (var r in Readers)
        {
            var status = StatusFor(r, null);
            if (status.Offset is null || status.State is ClockState.Simulation) continue;
            var state = status.State;
            lock (_clockWarned)
            {
                if (_clockWarned.TryGetValue(r.Config.Id, out var old) && old == state) continue;
                _clockWarned[r.Config.Id] = state;
            }
            var b = GetClockBreakdown(r);
            string parts = b.Text;
            if (state == ClockState.Drift)
            {
                _log.Warn($"SAAT FARKI: {r.Config.Name} saati referans saatten (NTP) doğrulanmış şekilde farklı — {parts}. " +
                          "Okuma zamanları değiştirilmedi; reader saatini kontrol edin.");
            }
            else if (state == ClockState.Verified)
            {
                _log.Info($"Saat uyumlu: {r.Config.Name} — {parts}.");
            }
            else
            {
                _log.Info($"Saat doğrulanamadı (uyarı yok, gerçek uyuşmazlık kanıtlanmadı): {r.Config.Name} — {parts}. {b.Reason}");
            }
        }
    }
}
