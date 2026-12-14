using System.Diagnostics;
using System.Text;
using Timing.App;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;
using Xunit.Abstractions;

namespace App.Tests;

/// <summary>
/// Revizyon 83: Canlı Parkur Takibi — tahmin motoru, GPX, geçmiş yarış analizi, rekor koşucuları, yeniden oynatma, geri test. Tahmin yalnızca
/// gerçek geçişlerden; hiçbir şey kaydedilmez, resmi sonuç / ham okuma değişmez.
/// </summary>
// Performans ölçümü duvar saatiyle yapılır: diğer test sınıflarıyla paralel koşunca CPU paylaşımı ölçümü bozuyordu (kalite kapısında 1051 ms;
// tek başına 45–225 ms). Sınıf paralel olmayan koleksiyonda çalışır.
[Collection(TrackingPerformanceCollection.Name)]
public class Revizyon83ParkurTakibiTests(ITestOutputHelper output)
{
    private static readonly DateTime Gun = new(2026, 11, 8, 9, 0, 0);
    private const double L = 21097;

    private static TrackRace HalfRace(DateTime? gun = null) => new(1, "21K", L, 1, gun ?? Gun,
    [
        new TrackPoint(0, 1, "START", PointKind.Start, 0),
        new TrackPoint(1, 2, "5K", PointKind.Checkpoint, 5000),
        new TrackPoint(2, 3, "10K", PointKind.Checkpoint, 10000),
        new TrackPoint(3, 4, "15K", PointKind.Checkpoint, 15000),
        new TrackPoint(4, 5, "20K", PointKind.Checkpoint, 20000),
        new TrackPoint(5, 6, "Finish", PointKind.Finish, L),
    ]);

    private static TrackPass P(int slot, double m, double sec) => new(slot, m, Gun.AddSeconds(sec));

    private static TrackAthlete A(int id, GenderClass g, params TrackPass[] passes) =>
        new(id, id.ToString(), "Sporcu " + id, "TUR", g, 1, 0, Gun, passes, false, "", passes.FirstOrDefault(p => p.Meters >= L)?.Time);

    private static TrackingRaceData Data(params TrackAthlete[] a) => new() { EventName = "test", Races = [HalfRace()], Athletes = a };

    private static PaceProfile EvenProfile(double finish) => PaceProfile.Even(finish);

    private static DistanceModel Model(double winner) => new(L, GenderClass.Male, [EvenProfile(winner)], [winner], 1, 10, 1);

    // ---------------- START ve geçmiş önbilgi ----------------

    [Fact]
    public void Resmi_START_ile_takip_kendiliginden_baslar_once_START_beklenir()
    {
        var tr = new LiveTracker();
        var data = Data(A(1, GenderClass.Male));
        var before = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(-5), null, null, null);
        Assert.Equal("START bekleniyor.", before.Message);
        Assert.Empty(before.Top);
        var after = tr.Compute(data, 1, GenderClass.Male, Gun.AddMinutes(3), null, null, null);
        Assert.Equal(180, after.ElapsedSeconds, 3);                      // kronometre resmi starttan, 5K beklenmez
        Assert.Equal(Gun, after.Start);

        var noStart = new TrackingRaceData { EventName = "t", Races = [HalfRace(gun: null) with { GunTime = null }], Athletes = [A(1, GenderClass.Male) with { OfficialStart = null }] };
        Assert.Contains("resmi START verilmedi", tr.Compute(noStart, 1, GenderClass.Male, Gun.AddHours(1), null, null, null).Message);
    }

    [Fact]
    public void Ilk_gercek_gecisten_once_yalnizca_gecmis_profilden_isimsiz_tahmini_favoriler_veri_yoksa_konum_yok()
    {
        var tr = new LiveTracker();
        var data = Data(A(1, GenderClass.Male), A(2, GenderClass.Male));
        var withHistory = tr.Compute(data, 1, GenderClass.Male, Gun.AddMinutes(10), Model(3600), null, null);
        Assert.Empty(withHistory.Top);                                    // kişiye özel konum / sıra uydurulmaz
        Assert.NotNull(withHistory.PriorLeaderMeters);
        Assert.Equal(L / 3600 * 600, withHistory.PriorLeaderMeters!.Value, 1);   // geçmiş kazanan temposu
        Assert.Contains("tahmini lider grubu", withHistory.Message);
        var late = tr.Compute(data, 1, GenderClass.Male, Gun.AddMinutes(30), Model(3600), null, null);
        Assert.Equal(5000, late.PriorLeaderMeters!.Value, 1);            // ilk gerçek nokta geçilmeden öteye taşınmaz

        var noHistory = tr.Compute(data, 1, GenderClass.Male, Gun.AddMinutes(10), null, null, null);
        Assert.Null(noHistory.PriorLeaderMeters);
        Assert.Contains("geçmiş yarış verisi yok", noHistory.Message);
    }

    // ---------------- canlı öğrenme ----------------

    [Fact]
    public void Ilk_gecisten_sonra_hiz_ogrenilir_eksik_noktada_durmaz_yeni_gecis_noktaya_sabitler()
    {
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var race = HalfRace();
        var a = A(1, GenderClass.Male, P(1, 5000, 1200));               // 5K 20:00 → 4,1667 m/sn
        var s25 = tr.StateOf(a, race, 1500, null, new HashSet<int>());
        Assert.Equal(6250, s25.Meters, 1);
        Assert.Equal(5000 / 1200.0, s25.SpeedMs, 6);
        Assert.Equal("10K", s25.NextPointName);
        Assert.Equal(L / (5000 / 1200.0), s25.PredictedFinishSeconds!.Value, 1);
        var s60 = tr.StateOf(a, race, 3600, null, new HashSet<int>());
        // Revizyon 88: gerçek 10K geçişi olmasa da konum durmaz (önceden 10K'da donup sonra sıçrıyordu); tahmini, güvenilirlik düşük.
        Assert.Equal(15000, s60.Meters, 1);
        Assert.NotEqual(TrackConfidence.Good, s60.Confidence);
        Assert.Contains("10K", s60.Note);

        var b = a with { Passes = [P(1, 5000, 1200), P(2, 10000, 2500)] };
        var at = tr.StateOf(b, race, 2500, null, new HashSet<int>());
        Assert.Equal(10000, at.Meters, 3);                                // gerçek geçişte konum noktaya sabitlenir
        Assert.Equal(TrackConfidence.Good, at.Confidence);
    }

    [Fact]
    public void Yontemler_10K_15K_20K_gecislerinden_ogrenir_yavaslayan_sporcuda_agirlikli_yontem_daha_gec_bitis_tahmin_eder()
    {
        var known = new List<KnownPoint> { new(5000, 1000), new(10000, 2050), new(15000, 3150), new(20000, 4300) };   // her etap yavaşlıyor
        double avg = PacePredictor.ElapsedAt(known, L, L, PredictionMethod.ConstantAverage, null)!.Value;
        double last = PacePredictor.ElapsedAt(known, L, L, PredictionMethod.LastSegment, null)!.Value;
        double weighted = PacePredictor.ElapsedAt(known, L, L, PredictionMethod.WeightedSegments, null)!.Value;
        Assert.True(last > weighted && weighted > avg, $"{avg} {weighted} {last}");
        Assert.Equal(4300 + 1097 / (5000 / 1150.0), last, 3);
        // Profil yöntemi: geçmişte yarışın ikinci yarısı yavaş → düz tempodan daha geç bitiriş.
        var tau = Enumerable.Range(0, PaceProfile.GridSize).Select(i => { double f = PaceProfile.GridFraction(i); return f * f * 0.3 + f * 0.7; }).ToArray();
        var slowing = new PaceProfile(4500, tau, 5);
        double prof = PacePredictor.ElapsedAt([new KnownPoint(10000, 2000)], L, L, PredictionMethod.HistoricalProfile, slowing)!.Value;
        double flat = PacePredictor.ElapsedAt([new KnownPoint(10000, 2000)], L, L, PredictionMethod.ConstantAverage, null)!.Value;
        Assert.True(prof > flat);
    }

    [Fact]
    public void Olagan_disi_gecis_hiz_hesabina_girmez_eksik_gecisler_atlanir()
    {
        // 15K okuması imkânsız hızlı (10K→15K 60 sn): hız hesabına girmez.
        var known = new List<KnownPoint> { new(5000, 1200), new(10000, 2400), new(15000, 2460) };
        var segs = PacePredictor.ValidSegments(known);
        Assert.DoesNotContain(segs, s => s.Dm / s.Ds > PacePredictor.MaxSpeed);
        Assert.Equal(5000 / 1200.0, PacePredictor.Speed(known, PredictionMethod.LastSegment)!.Value, 6);
        // Eksik 10K: 5K → 15K etabı tek etap olarak kullanılır.
        var gap = new List<KnownPoint> { new(5000, 1200), new(15000, 3600) };
        Assert.Equal(10000 / 2400.0, PacePredictor.Speed(gap, PredictionMethod.LastSegment)!.Value, 6);
    }

    [Fact]
    public void Uzun_sure_veri_yoksa_konum_belirsiz_reader_baglantisi_yoksa_guvenilirlik_duser()
    {
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var race = HalfRace();
        var a = A(1, GenderClass.Male, P(1, 5000, 1200));
        var stale = tr.StateOf(a, race, 1200 + 1200 * 3, null, new HashSet<int>());
        Assert.Equal(TrackConfidence.Stale, stale.Confidence);
        Assert.Contains("Uzun süredir yeni veri yok", stale.Note);
        var offline = tr.StateOf(a, race, 1300, null, new HashSet<int> { 3 });   // 10K noktasının (PointId 3) reader'ı bağlı değil
        Assert.Equal(TrackConfidence.Reduced, offline.Confidence);
        Assert.Contains("reader bağlantısı yok", offline.Note);
    }

    // ---------------- ilk üç, durumlar, FINISH ----------------

    [Fact]
    public void Ilk_uc_tahmini_konumdan_degisir_gercek_nokta_sirasi_ayri_DNS_DNF_DQ_disarida_FINISH_otomatik_verilmez()
    {
        var tr = new LiveTracker { Method = PredictionMethod.LastSegment };
        var a1 = A(1, GenderClass.Male, P(1, 5000, 1000), P(2, 10000, 2200));   // 10K'da önde ama yavaşlıyor
        var a2 = A(2, GenderClass.Male, P(1, 5000, 1100), P(2, 10000, 2210));   // hemen arkada, hızlanıyor
        var a3 = A(3, GenderClass.Male, P(1, 5000, 1150));             // daha yavaş: 10K'ya henüz varmadı
        var dnf = A(4, GenderClass.Male, P(1, 5000, 900), P(2, 10000, 1800)) with { Out = true, OutText = "DNF" };
        var data = Data(a1, a2, a3, dnf);
        var at = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(2210), null, null, null);
        Assert.Equal([1, 2, 3], at.Top.Select(t => t.Athlete.Id));
        Assert.DoesNotContain(at.Top, t => t.Athlete.Id == 4);           // DNF lider takibine girmez
        var later = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(2800), null, null, null);
        Assert.Equal(2, later.Top[0].Athlete.Id);                         // tahmini sıralama değişti
        Assert.Equal(2, later.Top[0].RealRank);                          // gerçek kontrol noktası sırası ayrı: 10K'yı ikinci geçti
        Assert.Equal([1, 2, 3], LiveTracker.RealOrder(data.Athletes.Where(x => !x.Out)).Select(x => x.Id));

        // Tahmini bitiriş süresi geçti ama gerçek FINISH yok: FINISHED yapılmaz, FINISH çizgisini geçmez.
        var far = tr.Compute(data, 1, GenderClass.Male, Gun.AddHours(5), null, null, null);
        Assert.All(far.Top, t => Assert.False(t.Finished));
        Assert.All(far.Top, t => Assert.True(t.Meters < L));

        // Gerçek FINISH: FINISH'te sabit, bitirenler önde.
        var fin = a3 with { Passes = [P(1, 5000, 1150), P(5, L, 4300)], FinishTime = Gun.AddSeconds(4300) };
        var withFinish = tr.Compute(Data(a1, a2, fin, dnf), 1, GenderClass.Male, Gun.AddSeconds(4400), null, null, null);
        Assert.Equal(3, withFinish.Top[0].Athlete.Id);
        Assert.True(withFinish.Top[0].Finished);
        Assert.Equal(L, withFinish.Top[0].Meters);
    }

    [Fact]
    public void Erkek_ve_kadin_ilk_uc_bagimsiz_farkli_start_zamanlari_kendi_startindan()
    {
        var tr = new LiveTracker();
        var m = A(1, GenderClass.Male, P(1, 5000, 1000));
        var w = A(2, GenderClass.Female, P(1, 5000, 1100));
        var lateGroup = A(3, GenderClass.Female, new TrackPass(1, 5000, Gun.AddSeconds(600 + 1000))) with { OfficialStart = Gun.AddMinutes(10), GroupId = 2 };
        var data = Data(m, w, lateGroup);
        var men = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(1700), null, null, null);
        var women = tr.Compute(data, 1, GenderClass.Female, Gun.AddSeconds(1700), null, null, null);
        Assert.Equal([1], men.Top.Select(t => t.Athlete.Id));
        Assert.Equal(2, women.Top.Count);
        var late = women.Top.Single(t => t.Athlete.Id == 3);
        Assert.Equal(1100, late.ElapsedSeconds, 3);                       // kendi grubunun resmi startından
        Assert.Equal(1000, late.LastPassSeconds!.Value, 3);
        Assert.Equal(2, women.Top[0].Athlete.Id);                         // geç başlayan kendi süresiyle: henüz daha geride
    }

    // ---------------- rekor koşucuları ----------------

    private static RecordInfo Rec(RecordScope k, double sec, params RecordSplit[] splits) =>
        new(k, L, GenderClass.Male, sec, "Rekortmen", "KEN", "2025-01-01", "Test kaynağı", "2026-12-14", splits, Distance: "21K");

    [Fact]
    public void WR_ve_CR_sanal_kosuculari_START_ile_baslar_ara_gecislerle_ya_da_modellenmis_tempoyla_ilerler_FINISHte_durur_siralamaya_girmez()
    {
        var wr = new RecordRunner(Rec(RecordScope.World, 3451, new RecordSplit(10000, 1600)), L);
        Assert.False(wr.Modeled);
        Assert.Equal(5000, wr.MetersAt(800), 3);                          // ilk 10K gerçek etap hızıyla
        Assert.Equal(10000, wr.MetersAt(1600), 3);
        Assert.Equal(1600, wr.SecondsAt(10000), 3);
        Assert.Equal(L, wr.MetersAt(4000));                               // süresi doldu: FINISH'te sabit
        var cr = new RecordRunner(Rec(RecordScope.Course, 3700), L);
        Assert.True(cr.Modeled);
        Assert.Equal(L / 2, cr.MetersAt(1850), 3);

        var tr = new LiveTracker();
        var data = Data(A(1, GenderClass.Male, P(1, 5000, 840)), A(2, GenderClass.Male, P(1, 5000, 900)), A(3, GenderClass.Male, P(1, 5000, 950)), A(4, GenderClass.Male, P(1, 5000, 990)));
        var s = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(1000), null, Rec(RecordScope.World, 3451), Rec(RecordScope.Course, 3700));
        Assert.Equal(3, s.Top.Count);                                     // beş işaretçi: ilk üç + WR + CR
        Assert.NotNull(s.World);
        Assert.NotNull(s.Course);
        Assert.DoesNotContain(s.Top, t => t.Athlete.Name == "Rekortmen");
        var gap = s.Gaps[1];
        Assert.NotNull(gap.WrMeters);
        Assert.NotNull(gap.FinishVsWr);                                   // anlık fark ile bitiriş farkı ayrı alanlar
        Assert.NotEqual(gap.WrSeconds, gap.FinishVsWr);
    }

    [Fact]
    public void Rekor_ihtimali_dusuk_guvenilirlikte_ihtimal_olarak_ilan_edilmez_rekor_kirildi_denmez()
    {
        var tr = new LiveTracker { Method = PredictionMethod.ConstantAverage };
        var fast = A(1, GenderClass.Male, P(1, 5000, 700));               // 5K'da rekor temposunun çok önünde
        var s = tr.Compute(Data(fast), 1, GenderClass.Male, Gun.AddSeconds(720), null, null, Rec(RecordScope.Course, 3700));
        Assert.Contains("güvenilirliği yetersiz", s.Alert);               // %25'ten önce güvenilir değil
        var later = fast with { Passes = [P(1, 5000, 700), P(2, 10000, 1400)] };
        var s2 = tr.Compute(Data(later), 1, GenderClass.Male, Gun.AddSeconds(1420), null, null, Rec(RecordScope.Course, 3700));
        Assert.StartsWith("PARKUR REKORU İHTİMALİ", s2.Alert);
        Assert.DoesNotContain("kırıldı", s2.Alert, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rekor_kaynagi_zorunlu_kadin_karma_ve_yalniz_kadin_ayri_dogrulanmamis_rekor_isaretlenir()
    {
        using var dir = new TempDir();
        var noSource = Rec(RecordScope.World, 3451) with { Source = "" };
        Assert.Contains("kaynağı zorunlu", noSource.Problem());
        Assert.Throws<InvalidOperationException>(() => RecordStore.SaveWorld(dir.Path, [noSource]));
        Assert.False(File.Exists(RecordStore.WorldPath(dir.Path)));
        var mixed = Rec(RecordScope.World, 3800) with { Gender = GenderClass.Female, WomenCategory = WomenRecordCategory.Mixed };
        var only = Rec(RecordScope.World, 3900) with { Gender = GenderClass.Female, WomenCategory = WomenRecordCategory.WomenOnly, VerifiedOn = "" };
        RecordStore.SaveWorld(dir.Path, [mixed, only]);
        var loaded = RecordStore.LoadWorld(dir.Path);
        Assert.Equal(3800, RecordStore.WorldFor(loaded, L, GenderClass.Female, WomenRecordCategory.Mixed)!.Seconds);
        Assert.Equal(3900, RecordStore.WorldFor(loaded, L, GenderClass.Female, WomenRecordCategory.WomenOnly)!.Seconds);
        Assert.False(RecordStore.WorldFor(loaded, L, GenderClass.Female, WomenRecordCategory.WomenOnly)!.Verified);
        Assert.Null(RecordStore.WorldFor(loaded, 10000, GenderClass.Female, WomenRecordCategory.Mixed));   // başka mesafe karışmaz
        Assert.Contains("Ara geçişler", (Rec(RecordScope.World, 3451, new RecordSplit(10000, 4000))).Problem());
    }

    // ---------------- GPX ----------------

    private static string Gpx(params (double Lat, double Lon)[] pts)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\"?><gpx version=\"1.1\" xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg>");
        foreach (var (lat, lon) in pts) sb.Append(System.FormattableString.Invariant($"<trkpt lat=\"{lat}\" lon=\"{lon}\"/>"));
        sb.Append("</trkseg></trk></gpx>");
        return sb.ToString();
    }

    private static GpxCourse Parse(string xml) => GpxCourse.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void GPX_yuklenir_uzunluk_resmi_mesafeyle_karsilastirilir_git_don_ve_tur_dogru_konumlanir_gecersiz_dosya_reddedilir()
    {
        // Ekvatorda 0,045° boylam ≈ 5004 m; git-dön: 0 → 0,045 → 0.
        var outBack = Parse(Gpx((0, 0), (0, 0.045), (0, 0)));
        Assert.Equal(2 * GpxCourse.Haversine(new GeoPoint(0, 0), new GeoPoint(0, 0.045)), outBack.Length, 3);
        var fit = GpxFit.Of(outBack, 10000, 1);
        Assert.InRange(Math.Abs(fit.DiffPercent), 0, 0.2);
        var going = outBack.At(fit.ToGpx(2500));
        var back = outBack.At(fit.ToGpx(7500));
        Assert.Equal(going.Lon, back.Lon, 4);                            // dönüşte aynı koordinat, farklı resmi metre
        Assert.True(outBack.At(fit.ToGpx(5000)).Lon > 0.0449);           // dönüş noktası

        // Tur: GPX bir tur (≈5 km), resmi 10 km, 2 tur → 7,5 km = ikinci turun ortası.
        var lap = Parse(Gpx((0, 0), (0, 0.045)));
        var lapFit = GpxFit.Of(lap, 10000, 2);
        Assert.True(lapFit.PerLap);
        Assert.Equal(lap.At(lapFit.ToGpx(2500)).Lon, lap.At(lapFit.ToGpx(7500)).Lon, 6);

        // Çok farklı uzunluk: şüpheli uyarısı (resmi metreler esas).
        Assert.True(GpxFit.Of(lap, 42195, 1).Suspicious);

        Assert.ThrowsAny<Exception>(() => Parse("<gpx><trk><trkseg><trkpt lat=\"0\" lon=\"0\"/></trkseg></trk></gpx>"));   // tek nokta
        Assert.ThrowsAny<Exception>(() => Parse(Gpx((95, 0), (0, 0.01))));                                               // geçersiz koordinat
        Assert.ThrowsAny<Exception>(() => Parse("<?xml version=\"1.0\"?><!DOCTYPE gpx [<!ENTITY x \"y\">]><gpx/>"));      // DTD yasak
    }

    // ---------------- yeniden oynatma ----------------

    [Fact]
    public void Yeniden_oynatma_yalnizca_o_ana_kadarki_gecisleri_verir_gelecek_veri_sizmaz_dns_dnf_dq_takibe_girmez()
    {
        var a = A(1, GenderClass.Male, P(1, 5000, 1000), P(2, 10000, 2000), P(5, L, 4300)) with { FinishTime = Gun.AddSeconds(4300) };
        var dnf = A(2, GenderClass.Male, P(1, 5000, 1100)) with { Out = true, OutText = "DNF" };
        var lateStart = A(3, GenderClass.Male) with { OfficialStart = Gun.AddHours(1) };
        var data = Data(a, dnf, lateStart);
        var cut = data.Until(Gun.AddSeconds(1500));
        var ca = cut.Athletes.Single(x => x.Id == 1);
        Assert.Single(ca.Passes);
        Assert.False(ca.Finished);                                        // FINISH henüz yok
        Assert.True(cut.Athletes.Single(x => x.Id == 2).Out);             // Revizyon 90 (kullanıcı kararı): DNS / DNF / DQ oynatmada da takibe girmez
        Assert.Null(cut.Athletes.Single(x => x.Id == 3).OfficialStart);   // henüz başlamadı
        Assert.Equal(Gun.AddSeconds(1500), cut.Cutoff);
        Assert.Equal(3, data.Athletes.Single(x => x.Id == 1).Passes.Count);   // özgün görüntü değişmedi
        var s = new LiveTracker().Compute(cut, 1, GenderClass.Male, Gun.AddSeconds(1500), null, null, null);
        Assert.All(s.Top, t => Assert.All(t.Athlete.Passes, p => Assert.True(p.Time <= Gun.AddSeconds(1500))));
    }

    // ---------------- geçmiş analiz ve geri test ----------------

    private static HistorySource Source(string key, int seed, int n)
    {
        var rnd = new Random(seed);
        var runners = new List<HistoryRunner>();
        for (int i = 0; i < n; i++)
        {
            double basePace = 0.17 + i * 0.002 + rnd.NextDouble() * 0.01;   // sn/m (≈ 2:50 – 5:00 /km)
            double fade = 1 + rnd.NextDouble() * 0.15;                     // ikinci yarı yavaşlama
            double[] fr = [5000 / L, 10000 / L, 15000 / L, 20000 / L];
            double t = 0, prev = 0;
            var secs = new double[4];
            for (int k = 0; k < 4; k++)
            {
                double m = fr[k] * L;
                t += (m - prev) * basePace * (1 + (fade - 1) * (m / L));
                secs[k] = t;
                prev = m;
            }
            double finish = t + (L - prev) * basePace * fade;
            runners.Add(new HistoryRunner(i % 3 == 0 ? GenderClass.Female : GenderClass.Male, finish, fr, secs, "H" + i, "TUR", i.ToString()));
        }
        return new HistorySource(key, "Arşiv " + key, 1, DateTime.UtcNow, [new HistoryDistance("21K", L, runners, "2025-11-09")]);
    }

    [Fact]
    public void Gecmis_analiz_seviye_profilleri_kurar_test_edilen_yarisi_disarida_birakir_geri_test_olculen_hatayla_yontem_secer()
    {
        var analysis = new HistoryAnalysis { Sources = [Source("A", 1, 60), Source("B", 2, 60), Source("C", 3, 60)] };
        var model = analysis.ModelFor(L, GenderClass.Male)!;
        Assert.Equal(3, model.Races);
        Assert.True(model.Levels.Count >= 2);
        Assert.All(model.Levels, l => Assert.True(l.Tau.Zip(l.Tau.Skip(1)).All(p => p.Second >= p.First)));   // eğri azalmaz
        Assert.True(model.MedianSecondHalfRatio > 1);                    // örnek veride ikinci yarı yavaş
        var without = analysis.ModelFor(L, GenderClass.Male, new HashSet<string> { analysis.Sources[0].Key })!;
        Assert.Equal(2, without.Races);                                   // dışlanan yarış modele girmez
        Assert.Null(analysis.ModelFor(10000, GenderClass.Male));          // mesafeler ayrı analiz edilir

        var bt = TrackingBacktest.Run(analysis);
        Assert.Equal(3, bt.Races);
        Assert.Equal(4, bt.Scores.Count);
        Assert.All(bt.Scores, s => Assert.True(s.Predictions > 0));
        Assert.Equal(bt.Scores.MinBy(s => s.MeanAbsError)!.Method, bt.Best);
        // Örnek veride sporcular yavaşlıyor: geçmiş profil sabit ortalamadan daha iyi tahmin etmeli (ölçülen).
        var prof = bt.Scores.Single(s => s.Method == PredictionMethod.HistoricalProfile);
        var avg = bt.Scores.Single(s => s.Method == PredictionMethod.ConstantAverage);
        Assert.True(prof.MeanAbsError < avg.MeanAbsError, $"profil {prof.MeanAbsError:0.0} ort {avg.MeanAbsError:0.0}");
        Assert.True(prof.Top3Checks > 0);
        output.WriteLine(bt.Note);
        foreach (var s in bt.Scores) output.WriteLine($"{TrackingBacktest.Name(s.Method)}: MAE {s.MeanAbsError:0.0} sn, max {s.MaxAbsError:0.0}, finiş {s.FinishMeanAbsError:0.0}, ilk3 {s.Top3SetAccuracy:P0}");
    }

    [Fact]
    public void Ayni_icerikli_arsiv_kopyasi_tek_yaris_sayilir_test_edilen_yarisin_kopyasi_modele_sizmaz()
    {
        // Arşivde aynı yarışın ikinci klasörü (ör. "… 2025ww" yedeği): içerik aynı, klasör farklı.
        var a = Source("A", 1, 40);
        var copy = a with { Folder = "A-kopya" };
        var analysis = new HistoryAnalysis { Sources = [a, copy, Source("B", 2, 40), new HistorySource("Bos", "Boş", 1, DateTime.UtcNow, [])] };
        Assert.Equal(2, analysis.RaceCount);                              // kopya ve verisiz kaynak sayılmaz
        Assert.Equal(1, analysis.CopyCount);
        Assert.Equal(80, analysis.RunnerCount);
        Assert.Equal(2, analysis.ModelFor(L, GenderClass.Male)!.Races);
        var without = analysis.ModelFor(L, GenderClass.Male, new HashSet<string> { a.Key })!;
        Assert.Equal(1, without.Races);                                   // A dışlanınca kopyası da dışlanır
        Assert.Equal(1, analysis.ModelFor(L, GenderClass.Male, new HashSet<string> { copy.Key })!.Races);
        Assert.Equal(2, TrackingBacktest.Run(analysis).Races);            // geri testte kopya ikinci kez ölçülmez
    }

    [Fact]
    public void Gecmis_analiz_onbellegi_yazilir_okunur_bozuk_onbellek_yok_sayilir()
    {
        using var dir = new TempDir();
        var analysis = new HistoryAnalysis { Sources = [Source("A", 1, 20)] };
        analysis.Backtest = TrackingBacktest.Run(analysis);
        analysis.Save(dir.Path);
        var back = HistoryAnalysis.Load(dir.Path)!;
        Assert.Equal(20, back.RunnerCount);
        Assert.Equal(analysis.Backtest.Best, back.Backtest!.Best);
        File.WriteAllText(HistoryAnalysis.CachePath(dir.Path), "{bozuk");
        Assert.Null(HistoryAnalysis.Load(dir.Path));
    }

    // ---------------- performans ----------------

    private static TrackingRaceData Many(int n)
    {
        var rnd = new Random(83);
        var list = new List<TrackAthlete>(n);
        for (int i = 0; i < n; i++)
        {
            double pace = 0.17 + rnd.NextDouble() * 0.28;                  // sn/m (≈ 2:50 – 7:30 /km)
            var passes = new List<TrackPass>();
            int slot = 1;
            foreach (double m in new[] { 5000.0, 10000, 15000 })
            {
                if (rnd.NextDouble() < 0.05) { slot++; continue; }        // eksik geçişler
                passes.Add(new TrackPass(slot++, m, Gun.AddSeconds(m * pace * (1 + rnd.NextDouble() * 0.05))));
            }
            list.Add(new TrackAthlete(i + 1, (i + 1).ToString(), "S" + i, "TUR", i % 2 == 0 ? GenderClass.Male : GenderClass.Female, 1, 0, Gun, passes,
                i % 97 == 0, i % 97 == 0 ? "DNF" : "", null));
        }
        return new TrackingRaceData { EventName = "perf", Races = [HalfRace()], Athletes = list };
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(10000)]
    public void Performans_binlerce_sporcuda_saniyelik_hesap_arayuzu_kilitlemeyecek_surede(int n)
    {
        var data = Many(n);
        var analysis = new HistoryAnalysis { Sources = [Source("A", 1, 200)] };
        var model = analysis.ModelFor(L, GenderClass.Male);
        foreach (var method in Enum.GetValues<PredictionMethod>())
        {
            var tr = new LiveTracker { Method = method };
            tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(3000), model, null, null);   // ısınma
            // Her tur ayrı ölçülür, ortanca alınır: tek bir anlık CPU / GC duraklaması sonucu belirlemez (sınır aynı: 1 sn).
            const int Rounds = 7;
            TrackSnapshot? s = null;
            var times = new List<double>(Rounds);
            for (int k = 0; k < Rounds; k++)
            {
                var sw = Stopwatch.StartNew();
                s = tr.Compute(data, 1, GenderClass.Male, Gun.AddSeconds(3000 + k), model, null, null);
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            double ms = times[Rounds / 2];
            output.WriteLine($"{n} sporcu, {TrackingBacktest.Name(method)}: tur başına ortanca {ms:0.0} ms (en uzun {times[^1]:0.0} ms), izlenen {s!.Tracked}");
            Assert.Equal(3, s.Top.Count);
            Assert.True(ms < 1000, $"{n} sporcu {method}: {ms:0} ms — saniyelik güncellemeye sığmıyor");
        }
        var cut = Stopwatch.StartNew();
        var until = data.Until(Gun.AddSeconds(2000));
        output.WriteLine($"{n} sporcu, oynatma kesiti: {cut.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.Equal(n, until.Athletes.Count);
    }

    // ---------------- gerçek yarış motoruyla veri güvenliği ----------------

    private static string Line(string chip, DateTime t) => IpicoLineBuilder.BuildTagLine(0, chip, 0, 1, t);

    private static string Write(TempDir dir, string name, params string[] lines)
    {
        string path = dir.File(name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Takip_GPX_ve_rekor_kaydi_ham_okumalari_resmi_sonuclari_ve_startlari_degistirmez_elle_gecis_analize_girmez()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "r83"));
        await using var rt = EventRuntime.CreateNew(Path.Combine(dir.Path, "r83", RaceFolder.DbFileName), "r83", DataClass.Real, new AppLog(dir.File("a.log")), new RuntimeOptions());
        var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
        int fin = rt.MainFinish!.Id;
        rt.SaveCourse(k10.Id, [new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
        int tp = rt.GetCourse(k10.Id).Points.First(p => p.Point.Kind == PointKind.Checkpoint).Point.Id;
        rt.SaveAthlete(new Athlete(0, "1", "058000000001", "Bir", "K", k10.Id, "TUR", "", "E", "", null));
        rt.SaveAthlete(new Athlete(0, "2", "058000000002", "İki", "K", k10.Id, "KEN", "", "E", "", null));
        rt.SaveAthlete(new Athlete(0, "3", "058000000003", "Üç", "K", k10.Id, "TUR", "", "K", "", null));
        rt.SaveAthlete(new Athlete(0, "4", "058000000004", "Dört", "K", k10.Id, "TUR", "", "E", "", AthleteStatus.Dns));
        int rTp = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.5", 10000, tp, false, ComputerName: "Saha PC")).Config.Id;
        int rFin = rt.SaveReader(new ReaderConfig(0, "Finish-1", "10.0.0.1", 10000, fin, false)).Config.Id;
        rt.SetGun(k10.Id, Gun, "test");
        rt.ImportPassFile(Write(dir, "t.txt", Line("058000000001", Gun.AddMinutes(16)), Line("058000000002", Gun.AddMinutes(17))), rTp);
        rt.ImportPassFile(Write(dir, "f.txt", Line("058000000001", Gun.AddMinutes(33))), rFin);
        rt.SaveAwardRules(new AwardRules(k10.Id, 0, 0, 0, 0, 0, 0));
        var manual = rt.SaveManualPasses(new ManualSaveRequest("3", [new ManualInput(tp, ManualInputMode.GunDegree, "0:18:00")], "form", "reader arızası", AcceptWarnings: true));
        Assert.True(manual.Saved, manual.Message);

        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        string results = string.Join("|", rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)).Select(r => $"{r?.Status}:{r?.GunTime}:{r?.MatTime}:{string.Join(",", r?.CourseTimes ?? [])}"));
        var gun = rt.Engine.Races.Single(r => r.Id == k10.Id).GunTime;

        var data = rt.TrackingSnapshot(force: true);
        var a1 = data.Athletes.Single(a => a.Bib == "1");
        Assert.True(a1.Finished);                                         // gerçek FINISH
        Assert.Equal([5000.0, 10000.0], a1.Passes.Select(p => p.Meters));
        Assert.Empty(data.Athletes.Single(a => a.Bib == "3").Passes);     // elle girilen derece analiz modeline girmez
        Assert.True(data.Athletes.Single(a => a.Bib == "4").Out);         // DNS
        Assert.Equal(GenderClass.Female, data.Athletes.Single(a => a.Bib == "3").Gender);
        Assert.Same(data, rt.TrackingSnapshot());                         // önbellek: her yenilemede yeniden kurulmaz

        var snap = new LiveTracker().Compute(data, k10.Id, GenderClass.Male, Gun.AddMinutes(25), null, null, null);
        Assert.Equal(["1", "2"], snap.Top.Select(t => t.Athlete.Bib));
        string gpx = Write(dir, "parkur.gpx", Gpx((41, 29), (41, 29.06), (41.0001, 29.1188)));
        var fit = rt.SaveCourseGpx(k10.Id, gpx);
        Assert.NotNull(rt.CourseGpxPath(k10.Id));
        Assert.Contains("GPX", fit.Text);
        Assert.Throws<InvalidOperationException>(() => rt.SaveCourseRecord(Rec(RecordScope.Course, 1800) with { Source = "", Distance = "10K", Meters = 10000 }));
        rt.SaveCourseRecord(Rec(RecordScope.Course, 1800) with { Distance = "10K", Meters = 10000 });
        Assert.Equal(1800, rt.CourseRecordFor("10K", GenderClass.Male)!.Seconds);

        Assert.Equal(raw, rt.Db.StreamTagReads((_, _, _) => { }));       // ham okuma eklenmedi / silinmedi
        Assert.Equal(results, string.Join("|", rt.Engine.Athletes.Select(a => rt.Engine.GetResult(a.Id)).Select(r => $"{r?.Status}:{r?.GunTime}:{r?.MatTime}:{string.Join(",", r?.CourseTimes ?? [])}")));
        Assert.Equal(gun, rt.Engine.Races.Single(r => r.Id == k10.Id).GunTime);
        Assert.Equal(AthleteStatus.Dns, rt.Engine.Athletes.Single(a => a.Bib == "4").StatusOverride);
    }

    [Fact]
    public async Task Gecmis_yaris_analizi_gecici_kopyadan_okur_kaynak_dosya_degismez_okunamayan_atlanir_ve_kaydedilir()
    {
        using var dir = new TempDir();
        string racesRoot = Path.Combine(dir.Path, "arsiv");
        string folder = Path.Combine(racesRoot, "Eski Yaris");
        Directory.CreateDirectory(folder);
        string db = Path.Combine(folder, RaceFolder.DbFileName);
        await using (var rt = EventRuntime.CreateNew(db, "Eski Yaris", DataClass.Real, new AppLog(dir.File("c.log")), new RuntimeOptions()))
        {
            var k10 = rt.SaveRace(new Race(0, "10K", 0, 10000, 1, null, 0));
            int fin = rt.MainFinish!.Id;
            rt.SaveCourse(k10.Id, [new(0, "5K", PointKind.Checkpoint, 5000), new(fin, "Finish", PointKind.Finish, 10000)]);
            int tp = rt.GetCourse(k10.Id).Points.First(p => p.Point.Kind == PointKind.Checkpoint).Point.Id;
            for (int i = 1; i <= 6; i++) rt.SaveAthlete(new Athlete(0, i.ToString(), $"05800000000{i}", "S" + i, "K", k10.Id, "TUR", "", "E", "", null));
            int rTp = rt.SaveReader(new ReaderConfig(0, "5K-1", "10.0.0.5", 10000, tp, false, ComputerName: "Saha PC")).Config.Id;
            int rFin = rt.SaveReader(new ReaderConfig(0, "Finish-1", "10.0.0.1", 10000, fin, false)).Config.Id;
            rt.SetGun(k10.Id, Gun, "test");
            rt.ImportPassFile(Write(dir, "t.txt", [.. Enumerable.Range(1, 6).Select(i => Line($"05800000000{i}", Gun.AddSeconds(900 + i * 30)))]), rTp);
            rt.ImportPassFile(Write(dir, "f.txt", [.. Enumerable.Range(1, 6).Select(i => Line($"05800000000{i}", Gun.AddSeconds(1850 + i * 70)))]), rFin);
        }
        Directory.CreateDirectory(Path.Combine(racesRoot, "Bozuk"));
        File.WriteAllText(Path.Combine(racesRoot, "Bozuk", RaceFolder.DbFileName), "bu bir sqlite dosyası değil");
        var before = Snapshot(racesRoot);

        var log = new AppLog(dir.File("logs"));
        var folders = HistoryAnalysis.FindRaces([racesRoot]);
        Assert.Equal(2, folders.Count);
        var analysis = await HistoryAnalysis.AnalyzeAsync(folders, null, dir.Path, log);
        Assert.Equal(before, Snapshot(racesRoot));                        // kaynak yarış dosyalarına yazılmadı (boyut + tarih + özet)
        Assert.Single(analysis.Sources);                                  // bozuk dosya atlandı
        Assert.Equal(6, analysis.RunnerCount);
        Assert.Empty(Directory.GetDirectories(dir.Path, "ybt-parkur-*")); // geçici kopyalar silindi
        // İkinci analiz: değişmeyen kaynak yeniden okunmaz (önceki sonuç kullanılır).
        var again = await HistoryAnalysis.AnalyzeAsync(folders, analysis, dir.Path, log);
        Assert.Same(analysis.Sources[0], again.Sources[0]);
    }

    private static string Snapshot(string root) => string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f =>
        $"{Path.GetRelativePath(root, f)}:{new FileInfo(f).Length}:{File.GetLastWriteTimeUtc(f):O}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))}"));

    /// <summary>
    /// Gerçek yarış arşivleri (YBT_R35_REAL; ';' ile ayrılmış yarış klasörleri ya da YBT.db yolları) GEÇİCİ KOPYADAN analiz edilir ve geri test
    /// ölçülür. Kaynak dosyalar değişmez. Değişken yoksa denetimsiz geçer. Sonuç YBT_R83_OUT dosyasına yazılır.
    /// </summary>
    [Fact]
    [Trait("Kategori", "VeriGuvenligi")]
    public async Task Gercek_yaris_arsivleri_gecici_kopyadan_analiz_edilir_geri_test_olculur_kaynak_degismez()
    {
        string? env = Environment.GetEnvironmentVariable("YBT_R35_REAL");
        if (string.IsNullOrWhiteSpace(env)) return;
        var folders = env.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(p)! : p)
            .Where(p => File.Exists(Path.Combine(p, RaceFolder.DbFileName))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count == 0) return;
        var stamps = folders.ToDictionary(f => f, f => { var fi = new FileInfo(Path.Combine(f, RaceFolder.DbFileName)); return (fi.Length, fi.LastWriteTimeUtc); });
        using var dir = new TempDir();
        var sw = Stopwatch.StartNew();
        var analysis = await HistoryAnalysis.AnalyzeAsync(folders, null, dir.Path, new AppLog(dir.File("logs")));
        double analyzeSec = sw.Elapsed.TotalSeconds;
        sw.Restart();
        analysis.Backtest = TrackingBacktest.Run(analysis);
        double btSec = sw.Elapsed.TotalSeconds;
        foreach (var f in folders)
        {
            var fi = new FileInfo(Path.Combine(f, RaceFolder.DbFileName));
            Assert.Equal(stamps[f], (fi.Length, fi.LastWriteTimeUtc));    // kaynak yarış dosyası değişmedi
        }
        var sb = new StringBuilder();
        sb.AppendLine($"Revizyon 83 gerçek arşiv analizi — {folders.Count} klasör denendi, {analysis.Sources.Count} okundu, {analysis.RaceCount} yarışta gerçek ara geçişli bitiren var (aynı içerikli {analysis.CopyCount} kopya tek sayıldı), {analysis.RunnerCount} bitiren.");
        sb.AppendLine($"Analiz süresi {analyzeSec:0.0} sn, geri test {btSec:0.0} sn.");
        foreach (var s in analysis.Sources)
        {
            sb.AppendLine($"  {s.EventName}: " + string.Join(", ", s.Distances.Select(d => $"{d.Name} ({d.Meters:0} m) {d.Runners.Count} sporcu")));
        }
        sb.AppendLine(analysis.Backtest.Note);
        foreach (var s in analysis.Backtest.Scores)
        {
            sb.AppendLine($"  {TrackingBacktest.Name(s.Method)}: {s.Predictions} tahmin, ort. mutlak hata {s.MeanAbsError:0.0} sn, en büyük {s.MaxAbsError:0.0} sn, " +
                          $"finiş ort. hata {s.FinishMeanAbsError:0.0} sn ({s.FinishPredictions}), ilk üç küme {s.Top3SetAccuracy:P1} / sıra {s.Top3OrderAccuracy:P1} ({s.Top3Checks} kontrol)");
            foreach (var c in s.Checkpoints) sb.AppendLine($"      %{c.Fraction * 100:0} noktası: {c.Predictions} tahmin, ort. {c.MeanAbsError:0.0} sn, en büyük {c.MaxAbsError:0.0} sn");
        }
        output.WriteLine(sb.ToString());
        if (Environment.GetEnvironmentVariable("YBT_R83_OUT") is { Length: > 0 } outFile) File.WriteAllText(outFile, sb.ToString());
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TrackingPerformanceCollection
{
    public const string Name = "Parkur Takibi performans ölçümü (paralel değil)";
}
