namespace Timing.Racing;

/// <summary>Sporcunun kendi mesafesinin parkurundaki bir nokta: nokta, parkur metresi ve (varsa) gerçek geçiş zamanı.</summary>
public readonly record struct CourseSlot(int PointId, string Name, PointKind Kind, double Metres, DateTime? Real);

/// <summary>Tahmin sonucu. <see cref="Ok"/> false ise <see cref="Time"/> boştur ve <see cref="Reason"/> nedenini söyler ("hesaplanamadı").</summary>
public sealed record InterpolationResult(bool Ok, DateTime? Time, int PrevIndex, int NextIndex, string Reason)
{
    public static InterpolationResult Fail(string reason, int prev = -1, int next = -1) => new(false, null, prev, next, reason);
}

/// <summary>
/// Revizyon 26: eksik ara nokta (TP) geçişinin doğrusal tahmini — deterministik, yalnızca okur.
/// <para>Tahmini = Önceki + (Sonraki − Önceki) × (EksikM − ÖncekiM) / (SonrakiM − ÖncekiM)</para>
/// Önceki / sonraki: sporcunun AYNI parkurunda eksik noktadan önceki ve sonraki en yakın GERÇEK geçişler (kendi metreleri ve zamanları).
/// Tahmin üretilmez (hesaplanamadı): Start ya da Finish; önceki veya sonraki gerçek geçiş yok; metre eksik; metre ya da zaman sırası
/// hatalı; ilgili noktalardan birinin saati güvenilir değil; kesinti aralığı verilmiş ve tahmin aralığın dışında.
/// Sonuç resmi süre değildir: ham okuma, Gun / Mat Time ve sayaçlara girmez.
/// </summary>
public static class PassInterpolator
{
    public const string Method = "Doğrusal interpolasyon (metre oranı)";

    public static InterpolationResult Estimate(IReadOnlyList<CourseSlot> slots, int missing,
        IReadOnlySet<int>? unreliablePoints = null, (DateTime From, DateTime To)? window = null)
    {
        if (missing < 0 || missing >= slots.Count) return InterpolationResult.Fail("Nokta sporcunun parkurunda değil.");
        var m = slots[missing];
        if (m.Kind == PointKind.Start) return InterpolationResult.Fail("Start tahmin edilmez.");
        if (m.Kind == PointKind.Finish) return InterpolationResult.Fail("Finish tahmin edilmez.");
        if (m.Real is not null) return InterpolationResult.Fail("Noktada gerçek geçiş var; tahmin gerekmez.");

        int prev = -1, next = -1;
        for (int i = missing - 1; i >= 0; i--)
        {
            if (slots[i].Real is not null) { prev = i; break; }
        }
        for (int i = missing + 1; i < slots.Count; i++)
        {
            if (slots[i].Real is not null) { next = i; break; }
        }
        if (prev < 0)
        {
            return InterpolationResult.Fail(missing == 0 || slots.Take(missing).All(s => s.Kind != PointKind.Start)
                ? $"Önceki gerçek geçiş yok: \"{m.Name}\" öncesindeki noktalarda okuma yok (parkurda Start yok; resmi start sporcunun ölçümü sayılmaz)."
                : $"Önceki gerçek geçiş yok: start matında ve \"{m.Name}\" öncesindeki kontrol noktalarında okuma yok.", prev, next);
        }
        if (next < 0) return InterpolationResult.Fail($"Sonraki gerçek geçiş yok: \"{m.Name}\" sonrasındaki noktalarda okuma yok.", prev, next);

        var p = slots[prev];
        var n = slots[next];
        if (m.Metres <= 0) return InterpolationResult.Fail($"\"{m.Name}\" noktasının metresi tanımlı değil.", prev, next);
        if (n.Metres <= 0 || (p.Metres <= 0 && p.Kind != PointKind.Start))
        {
            return InterpolationResult.Fail("Önceki ya da sonraki noktanın metresi tanımlı değil.", prev, next);
        }
        if (!(p.Metres < m.Metres && m.Metres < n.Metres))
        {
            return InterpolationResult.Fail($"Metre sırası hatalı ({p.Name} {p.Metres} m, {m.Name} {m.Metres} m, {n.Name} {n.Metres} m).", prev, next);
        }
        var pt = p.Real!.Value;
        var nt = n.Real!.Value;
        if (nt <= pt) return InterpolationResult.Fail($"Zaman sırası hatalı ({p.Name} {pt:HH:mm:ss} ≥ {n.Name} {nt:HH:mm:ss}).", prev, next);
        if (unreliablePoints is not null)
        {
            foreach (var s in new[] { p, m, n })
            {
                if (unreliablePoints.Contains(s.PointId)) return InterpolationResult.Fail($"\"{s.Name}\" noktasının reader saati güvenilir değil.", prev, next);
            }
        }

        // Ondalık aritmetik (tick, metre — Revizyon 43-C: ondalıklı metre): aynı girdi her zaman aynı sonucu verir.
        long span = nt.Ticks - pt.Ticks;
        decimal num = (decimal)(m.Metres - p.Metres);
        decimal den = (decimal)(n.Metres - p.Metres);
        var time = new DateTime(pt.Ticks + (long)Math.Round((decimal)span * num / den, MidpointRounding.AwayFromZero), pt.Kind);
        if (window is { } w && (time < w.From || time > w.To))
        {
            return InterpolationResult.Fail($"Tahmin ({time:HH:mm:ss}) bildirilen kesinti aralığının ({w.From:HH:mm:ss}–{w.To:HH:mm:ss}) dışında.", prev, next);
        }
        return new InterpolationResult(true, time, prev, next, "");
    }
}
