using Timing.App.Manual;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: bir tahmin yönteminin geçmiş yarışlardaki ölçülen hatası (saniye; yalnızca gerçek geçişlerle ölçülür).</summary>
public sealed record MethodScore(PredictionMethod Method, int Predictions, double MeanAbsError, double MaxAbsError, double FinishMeanAbsError,
    int FinishPredictions, double Top3SetAccuracy, double Top3OrderAccuracy, int Top3Checks, IReadOnlyList<CheckpointScore> Checkpoints);

/// <summary>Kontrol noktası oranına göre hata (ör. %24 ≈ maratonda 10K).</summary>
public sealed record CheckpointScore(double Fraction, int Predictions, double MeanAbsError, double MaxAbsError);

/// <summary>Revizyon 83: geri test özeti. Seçilen yöntem = en düşük ölçülen ortalama mutlak hata.</summary>
public sealed record BacktestSummary(DateTime CreatedUtc, int Races, int Runners, IReadOnlyList<MethodScore> Scores, PredictionMethod Best, string Note);

/// <summary>
/// Revizyon 83: tahmin yöntemlerinin geçmiş yarışlarda sınanması. Her yarış SIRAYLA test edilir ve onun verisi geçmiş profile girmez
/// (bir-yarış-dışarıda); her kontrol noktası, sporcunun yalnızca O NOKTADAN ÖNCEKİ gerçek geçişleriyle tahmin edilir (gelecek veri yok).
/// Ölçülen şey kontrol noktalarına varış süresidir: iki reader arasındaki gerçek konum GPS olmadan ölçülemez, bu yüzden "konum doğruluğu"
/// yüzdesi üretilmez.
/// </summary>
public static class TrackingBacktest
{
    public static BacktestSummary Run(HistoryAnalysis analysis, int maxRunnersPerDistance = 400)
    {
        var methods = Enum.GetValues<PredictionMethod>();
        var acc = methods.ToDictionary(m => m, _ => new Acc());
        int races = 0, runners = 0;
        foreach (var source in analysis.UniqueSources)   // aynı yarışın kopyası iki kez ölçülmez
        {
            var exclude = new HashSet<string> { source.Key };   // ModelFor kopyalarını da dışlar
            bool used = false;
            foreach (var dist in source.Distances)
            {
                foreach (var gender in new[] { GenderClass.Male, GenderClass.Female })
                {
                    var group = dist.Runners.Where(r => r.Gender == gender).OrderBy(r => r.FinishSeconds).ToList();
                    if (group.Count == 0) continue;
                    var model = analysis.ModelFor(dist.Meters, gender, exclude);   // test edilen yarış modele girmez
                    // İlk sıralar her zaman; kalanlar eşit aralıklı örnek (hesap süresi sınırı).
                    var sample = group.Count <= maxRunnersPerDistance ? group
                        : group.Take(50).Concat(group.Skip(50).Where((_, i) => i % Math.Max(1, (group.Count - 50) / (maxRunnersPerDistance - 50)) == 0)).ToList();
                    foreach (var r in sample)
                    {
                        used = true;
                        runners++;
                        var known = r.Fractions.Select((f, i) => new KnownPoint(f * dist.Meters, r.Seconds[i])).ToList();
                        known.Add(new KnownPoint(dist.Meters, r.FinishSeconds));
                        foreach (var m in methods)
                        {
                            for (int k = 1; k < known.Count; k++)
                            {
                                var before = known.Take(k).ToList();
                                double? rough = PacePredictor.Speed(before, PredictionMethod.ConstantAverage) is { } v && v > 0 ? dist.Meters / v : null;
                                var profile = model?.ProfileFor(rough);
                                if (PacePredictor.ElapsedAt(before, known[k].Meters, dist.Meters, m, profile) is not { } pred) continue;
                                double err = Math.Abs(pred - known[k].Seconds);
                                acc[m].Add(known[k].Meters / dist.Meters, err, k == known.Count - 1);
                            }
                        }
                    }
                    // İlk üç: liderin her ara noktaya vardığı anda, o ana kadarki gerçek geçişlerle tahmini konum sıralaması ↔ o noktadaki gerçek ilk üç.
                    if (group.Count >= 4) Top3(group, dist.Meters, model, methods, acc);
                }
            }
            if (used) races++;
        }
        var scores = methods.Select(m => acc[m].Score(m)).ToList();
        var valid = scores.Where(s => s.Predictions > 0).ToList();
        var best = valid.Count > 0 ? valid.MinBy(s => s.MeanAbsError)!.Method : PredictionMethod.WeightedSegments;
        string note = valid.Count == 0
            ? "Geçmiş yarışlarda gerçek ara geçişli bitiren yok — yöntem ölçülemedi, varsayılan (ağırlıklı etap hızı) kullanılıyor."
            : $"{races} yarış, {runners} sporcu üzerinde ölçüldü; en düşük ortalama mutlak hata: {Name(best)}.";
        return new BacktestSummary(DateTime.UtcNow, races, runners, scores, best, note);
    }

    private static void Top3(List<HistoryRunner> group, double meters, DistanceModel? model, PredictionMethod[] methods, Dictionary<PredictionMethod, Acc> acc)
    {
        var top = group.Take(40).ToList();   // ilk üç adayları en hızlı bitirenler arasındadır
        var fracs = top.SelectMany(r => r.Fractions).Select(f => Math.Round(f, 3)).Distinct().Order().ToList();
        foreach (double f in fracs)
        {
            var arrivals = top.Select(r => (R: r, T: TimeAt(r, f))).Where(x => x.T is not null).OrderBy(x => x.T).ToList();
            if (arrivals.Count < 3) continue;
            double now = arrivals[0].T!.Value;   // lider noktaya vardığı an
            var truth = arrivals.Take(3).Select(x => x.R).ToList();
            foreach (var m in methods)
            {
                var est = top.Select(r =>
                {
                    var known = r.Fractions.Select((x, i) => new KnownPoint(x * meters, r.Seconds[i])).Where(k => k.Seconds <= now).ToList();
                    double? rough = PacePredictor.Speed(known, PredictionMethod.ConstantAverage) is { } v && v > 0 ? meters / v : null;
                    double pos = known.Count == 0 ? 0 : PacePredictor.MetersAt(known, now, meters, m, model?.ProfileFor(rough), meters) ?? 0;
                    return (R: r, Pos: pos);
                }).OrderByDescending(x => x.Pos).Take(3).Select(x => x.R).ToList();
                acc[m].AddTop3(est.ToHashSet().SetEquals(truth), est.SequenceEqual(truth));
            }
        }
    }

    private static double? TimeAt(HistoryRunner r, double f)
    {
        for (int i = 0; i < r.Fractions.Length; i++)
        {
            if (Math.Abs(r.Fractions[i] - f) < 0.0015) return r.Seconds[i];
        }
        return null;
    }

    public static string Name(PredictionMethod m) => m switch
    {
        PredictionMethod.ConstantAverage => "Sabit ortalama hız",
        PredictionMethod.LastSegment => "Son etap hızı",
        PredictionMethod.WeightedSegments => "Ağırlıklı etap hızı",
        _ => "Geçmiş yarış profili",
    };

    private sealed class Acc
    {
        private readonly List<(double F, double E, bool Finish)> _errs = [];
        private int _setOk, _orderOk, _checks;

        public void Add(double f, double e, bool finish) => _errs.Add((f, e, finish));

        public void AddTop3(bool set, bool order)
        {
            _checks++;
            if (set) _setOk++;
            if (order) _orderOk++;
        }

        public MethodScore Score(PredictionMethod m)
        {
            var fin = _errs.Where(x => x.Finish).ToList();
            var cps = _errs.GroupBy(x => Math.Round(x.F * 20) / 20)   // %5'lik dilimler
                .OrderBy(g => g.Key).Select(g => new CheckpointScore(g.Key, g.Count(), g.Average(x => x.E), g.Max(x => x.E))).ToList();
            return new MethodScore(m, _errs.Count, _errs.Count > 0 ? _errs.Average(x => x.E) : 0, _errs.Count > 0 ? _errs.Max(x => x.E) : 0,
                fin.Count > 0 ? fin.Average(x => x.E) : 0, fin.Count, _checks > 0 ? (double)_setOk / _checks : 0, _checks > 0 ? (double)_orderOk / _checks : 0,
                _checks, cps);
        }
    }
}
