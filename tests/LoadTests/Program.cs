// Timing Control Center — yük testi.
// Kullanım: LoadTests [sporcu_sayısı] [ham_okuma_sayısı] [reader_başına_satır]
// Varsayılan: 100000 sporcu, 10000000 ham okuma, 20 reader × 50000 satır.
// Gerçek donanım kullanmaz. Tüm veriler geçici klasörde SİMÜLASYON/GERÇEK sınıflı deneme dosyalarına yazılır ve sonunda silinir.

using System.Diagnostics;
using System.Globalization;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Simulator;
using Timing.Storage;

int athleteCount = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 100_000;
long readCount = args.Length > 1 ? long.Parse(args[1], CultureInfo.InvariantCulture) : 10_000_000;
int linesPerReader = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 50_000;

string dir = Path.Combine(Path.GetTempPath(), "tcc-loadtest-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(dir);
var log = new AppLog(Path.Combine(dir, "log"));
var inv = CultureInfo.InvariantCulture;
void Report(string name, string value) => Console.WriteLine($"{name,-58} {value}");
string Mb(long bytes) => (bytes / 1048576.0).ToString("N0", inv) + " MB";

Console.WriteLine($"YÜK TESTİ  —  {athleteCount:N0} sporcu, {readCount:N0} ham okuma, 20 reader × {linesPerReader:N0} satır");
Console.WriteLine($"Makine: {Environment.ProcessorCount} çekirdek, .NET {Environment.Version}, klasör {dir}");
Console.WriteLine(new string('-', 90));

try
{
    // ------------------------------------------------------------------ 1) Büyük yarış: sporcular + ham okumalar
    string path = Path.Combine(dir, "buyuk.tcc");
    var gun = new DateTime(2026, 12, 6, 9, 0, 0);
    var sw = Stopwatch.StartNew();
    var sample = SampleData.Generate(athleteCount);
    Report("Örnek sporcu üretimi", $"{sw.ElapsedMilliseconds:N0} ms");

    sw.Restart();
    var db = EventDatabase.Create(path, "Yük testi", DataClass.Sim);
    foreach (var r in sample.Races) db.SaveRace(r with { GunTime = r.DistanceM > 0 ? gun : null });
    foreach (var p in sample.Points) db.SavePoint(p);
    foreach (var r in sample.Readers) db.SaveReader(r);
    db.SaveAthletes(sample.Athletes);
    Report($"{athleteCount:N0} sporcunun veritabanına yazılması", $"{sw.ElapsedMilliseconds:N0} ms");

    var engine = new RaceEngine(TimeSpan.FromSeconds(30));
    engine.Load(db.GetRaces(), db.GetPoints(), db.GetAthletes());
    var races = db.GetRaces().ToDictionary(r => r.Id);
    var points = db.GetPoints();
    var readers = db.GetReaders();

    // Her sporcu için her noktada bir geçiş; geçiş başına okuma sayısı toplam hedefi tutturacak kadar.
    int perPoint = (int)Math.Max(1, (readCount + (long)athleteCount * points.Count - 1) / ((long)athleteCount * points.Count));
    var session = Guid.NewGuid();
    var batch = new List<RawRead>(5000);
    long written = 0, applied = 0;
    var ingest = Stopwatch.StartNew();
    var lastTick = Stopwatch.StartNew();
    long lastWritten = 0;
    double minRate = double.MaxValue;

    void Flush()
    {
        if (batch.Count == 0) return;
        db.AppendReads(batch);
        foreach (var row in batch)
        {
            if (row.Kind == RecordKind.TagRead && row.LrcOk)
            {
                int pointId = readers[row.ReaderId - 1].PointId;
                if (engine.ApplyRead(row.TagId!, pointId, row.ReaderTime!.Value)) applied++;
            }
        }
        written += batch.Count;
        batch.Clear();
        if (lastTick.ElapsedMilliseconds >= 5000)
        {
            double rate = (written - lastWritten) / lastTick.Elapsed.TotalSeconds;
            minRate = Math.Min(minRate, rate);
            Console.WriteLine($"    … {written:N0} satır, anlık hız {rate:N0} satır/sn");
            lastWritten = written;
            lastTick.Restart();
        }
    }

    for (int pi = 0; pi < points.Count && written + batch.Count < readCount; pi++)
    {
        var point = points[pi];
        var pointReaders = readers.Where(r => r.PointId == point.Id).ToList();
        foreach (var a in sample.Athletes)
        {
            if (written + batch.Count >= readCount) break;
            var race = races[a.RaceId];
            var offset = RaceScenario.PassOffset(a, race, point, 2026) ?? TimeSpan.FromSeconds(a.Id % 3600);
            var t = gun + offset;
            for (int k = 0; k < perPoint; k++)
            {
                // Ana ve yedek reader sırayla; okumalar 200 ms arayla (tek geçiş içinde).
                var reader = pointReaders[k % pointReaders.Count];
                string line = IpicoLineBuilder.BuildTagLine(0, a.ChipId, (byte)(k & 3), 1, t.AddMilliseconds(k * 200));
                var p = IpicoLineParser.Parse(line);
                batch.Add(new RawRead(reader.Id, session, p.Raw, p.Kind, p.LrcOk, p.Tag!.TagId, p.Tag.ReaderTime, null, DateTime.UtcNow, Stopwatch.GetTimestamp()));
                if (batch.Count == 5000) Flush();
            }
        }
    }
    Flush();
    ingest.Stop();
    Report($"{written:N0} ham okuma: üret + çözümle + diske yaz + motora uygula", $"{ingest.Elapsed.TotalSeconds:N1} sn");
    Report("  ortalama hız", $"{written / ingest.Elapsed.TotalSeconds:N0} satır/sn");
    if (minRate < double.MaxValue) Report("  en düşük 5 sn'lik hız", $"{minRate:N0} satır/sn");
    Report("  sporcuyla eşleşen okuma", $"{applied:N0}");

    sw.Restart();
    var changed = engine.Recalculate();
    Report($"İlk tam sonuç hesabı ve sıralama ({changed.Count:N0} sporcu)", $"{sw.ElapsedMilliseconds:N0} ms");
    Report("  finish yapan", $"{engine.FinishedCount:N0}");
    long expectedFinished = engine.FinishedCount;

    // Tek bir yeni finisher geldiğinde artımlı hesap.
    var late = sample.Athletes.Last(a => races[a.RaceId].DistanceM > 0);
    sw.Restart();
    for (int i = 0; i < 100; i++)
    {
        engine.ApplyRead(late.ChipId, points[^1].Id, gun.AddHours(7).AddSeconds(i * 40));
        engine.Recalculate();
    }
    Report("Artımlı hesap (1 yeni geçiş → yeniden sıralama), ortalama", $"{sw.Elapsed.TotalMilliseconds / 100:N2} ms");

    Report("Veritabanı dosya boyutu", Mb(db.FileSizeBytes()));
    Report("Süreç bellek kullanımı (çalışma kümesi)", Mb(Process.GetCurrentProcess().WorkingSet64));

    sw.Restart();
    int tagReads = db.ReadsForTag(sample.Athletes[athleteCount / 2].ChipId).Count;
    Report($"Tek chip'in okumalarını sorgulama ({tagReads} kayıt)", $"{sw.Elapsed.TotalMilliseconds:N1} ms");

    sw.Restart();
    db.Dispose();
    Report("Veritabanını kapatma (WAL birleştirme)", $"{sw.ElapsedMilliseconds:N0} ms");
    Report("Kapalı dosya boyutu", Mb(new FileInfo(path).Length));
    engine = null!;
    sample = null!;
    GC.Collect();

    // ------------------------------------------------------------------ 2) Yeniden açma: çökme/yeniden başlatma sonrası kurtarma
    sw.Restart();
    await using (var rt = EventRuntime.Open(path, log, new RuntimeOptions()))
    {
        Report($"Yarışı yeniden açma: {rt.Db.RawCount:N0} okumadan sonuçları baştan kurma", $"{sw.Elapsed.TotalSeconds:N1} sn");
        Report("  yeniden kurulan finish sayısı (beklenen " + (expectedFinished).ToString("N0", inv) + ")", $"{rt.Engine.FinishedCount:N0}");
        Report("  ham kayıt sayısı (beklenen " + written.ToString("N0", inv) + ")", $"{rt.Db.RawCount:N0}");
        sw.Restart();
        string check = rt.Db.QuickCheck();
        Report("  bütünlük denetimi (quick_check)", $"{check}, {sw.Elapsed.TotalSeconds:N1} sn");
        Report("  bellek kullanımı (çalışma kümesi)", Mb(Process.GetCurrentProcess().WorkingSet64));
        bool ok = rt.Db.RawCount == written && check == "ok";
        Console.WriteLine(ok ? "  SONUÇ: BAŞARILI" : "  SONUÇ: BAŞARISIZ");
        if (!ok) Environment.ExitCode = 1;
    }
    File.Delete(path);

    // ------------------------------------------------------------------ 3) 20 eş zamanlı reader (TCP, uçtan uca)
    Console.WriteLine(new string('-', 90));
    foreach (int tagThreads in new[] { 1, 3, 6 })
    {
    const int readerCount = 20;
    var servers = Enumerable.Range(0, readerCount).Select(_ => new TcpSimulatorServer()).ToList();
    await using (var rt = EventRuntime.CreateNew(Path.Combine(dir, $"yirmi{tagThreads}.tcc"), "20 reader", DataClass.Real, log, new RuntimeOptions { TagThreads = tagThreads }))
    {
        rt.SaveRace(new Race(0, "Marathon", 1, 42195, 1, gun, 0));
        int finish = rt.Engine.Points.Single(p => p.Kind == PointKind.Finish).Id;
        rt.ImportAthletes([.. Enumerable.Range(1, 20000).Select(i =>
            new ImportedAthlete(i.ToString(inv), SampleData.ChipFor(i), "Ad", "Soyad", "Marathon", "TUR", "", "E", "30-34"))]);
        for (int i = 0; i < readerCount; i++) rt.SaveReader(new ReaderConfig(0, $"R{i + 1}", "127.0.0.1", servers[i].Port, finish, true));
        rt.ConnectAll();
        while (servers.Any(s => s.ClientCount == 0)) await Task.Delay(20);

        // Satırları önceden hazırla ki ölçüm yalnızca alma + kaydetme + işleme süresini kapsasın.
        var payloads = Enumerable.Range(0, readerCount).Select(index =>
        {
            var chunks = new List<string>();
            var sb = new System.Text.StringBuilder();
            for (int n = 0; n < linesPerReader; n++)
            {
                sb.Append(IpicoLineBuilder.BuildTagLine(0, SampleData.ChipFor(1 + (n + index * 997) % 20000), 0, 1, gun.AddHours(2).AddMilliseconds(n * 100.0))).Append("\r\n");
                if (n % 500 == 499)
                {
                    chunks.Add(sb.ToString());
                    sb.Clear();
                }
            }
            if (sb.Length > 0) chunks.Add(sb.ToString());
            return chunks;
        }).ToList();

        long expected = (long)readerCount * linesPerReader;
        long maxPending = 0;
        sw.Restart();
        var senders = servers.Select((server, index) => Task.Run(async () =>
        {
            foreach (string chunk in payloads[index]) await server.SendAsync(chunk);
        })).ToList();
        while (rt.Db.RawCount < expected && sw.Elapsed < TimeSpan.FromMinutes(10))
        {
            maxPending = Math.Max(maxPending, rt.PendingLines);
            await Task.Delay(25);
        }
        await Task.WhenAll(senders);
        await rt.FlushAsync(TimeSpan.FromSeconds(30));
        sw.Stop();

        Report($"[Tag Threads = {tagThreads}] 20 reader × {linesPerReader:N0} = {expected:N0} satır, uçtan uca", $"{sw.Elapsed.TotalSeconds:N1} sn");
        Report("  ortalama hız", $"{expected / sw.Elapsed.TotalSeconds:N0} satır/sn");
        Report("  kuyrukta en çok bekleyen satır", $"{maxPending:N0}");
        Report("  diske yazılan / beklenen", $"{rt.Db.RawCount:N0} / {expected:N0}");
        Report("  reader başına satır (en az – en çok)", $"{rt.Readers.Min(r => r.Lines):N0} – {rt.Readers.Max(r => r.Lines):N0}");
        Report("  geçersiz satır", $"{rt.InvalidLines:N0}");
        Report("  reader'lara gönderilen bayt (0 olmalı)", $"{servers.Sum(s => s.BytesReceivedFromClients):N0}");
        bool ok = rt.Db.RawCount == expected && rt.InvalidLines == 0 && rt.Readers.All(r => r.Lines == linesPerReader) && servers.Sum(s => s.BytesReceivedFromClients) == 0;
        Console.WriteLine(ok ? "  SONUÇ: BAŞARILI (kayıp yok)" : "  SONUÇ: BAŞARISIZ");
        if (!ok) Environment.ExitCode = 1;
    }
    foreach (var s in servers) await s.DisposeAsync();
    }
}
finally
{
    try
    {
        Directory.Delete(dir, recursive: true);
    }
    catch (IOException)
    {
    }
}
return Environment.ExitCode;
