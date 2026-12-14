namespace Timing.App.Tracking;

/// <summary>
/// Revizyon 86: geçmiş yarış oynatıcısı (Parkur Takibi "Geçmiş Yarış" modu). Saf durum makinesi — WPF yok, veri YAZMAZ, merkezi sunucuya
/// hiçbir olay göndermez. Oynatma saati seçilen mesafenin ORİJİNAL resmi START'ından (<see cref="From"/>) başlar (kronometre 00:00:00);
/// Oynat ile gerçek geçen süre × hız kadar ilerler; sonda kendiliğinden durur. Zaman çubuğu (<see cref="Seek"/>) ileri / geri alınabilir.
/// Görüntüye yalnızca <see cref="Clock"/> anına kadar gerçekleşmiş geçişler girer (<see cref="TrackingRaceData.Until"/>).
/// </summary>
public sealed class ReplayPlayer
{
    /// <summary>Kullanılabilir oynatma hızları.</summary>
    public static readonly IReadOnlyList<int> Speeds = [1, 2, 5, 10, 20, 50];

    /// <summary>Tek ekran turunda en çok bu kadar gerçek süre işlenir (pencere donup açılınca saat sıçramasın).</summary>
    public static readonly TimeSpan MaxStep = TimeSpan.FromSeconds(2);

    public DateTime From { get; private set; }
    public DateTime To { get; private set; }
    public DateTime Clock { get; private set; }
    public bool Playing { get; private set; }
    public bool HasRange { get; private set; }
    public int Speed { get; private set; } = 1;

    /// <summary>Resmi START'tan bu yana oynatılan süre (kronometre).</summary>
    public TimeSpan Elapsed => HasRange ? Clock - From : TimeSpan.Zero;
    public TimeSpan Length => HasRange ? To - From : TimeSpan.Zero;
    public double Fraction => HasRange && To > From ? Math.Clamp((Clock - From).TotalSeconds / (To - From).TotalSeconds, 0, 1) : 0;
    public bool AtEnd => HasRange && Clock >= To;

    /// <summary>
    /// Mesafenin oynatma aralığı: başlangıç = mesafenin resmi START'ı (yoksa sporcuların en erken resmi startı); bitiş = mesafedeki son gerçek
    /// geçiş / FINISH + 1 dk. Resmi START yoksa null (oynatılacak yarış yok).
    /// </summary>
    public static (DateTime From, DateTime To)? RangeFor(TrackingRaceData data, int raceId)
    {
        var race = data.Races.FirstOrDefault(r => r.Id == raceId);
        if (race is null) return null;
        var athletes = data.Athletes.Where(a => a.RaceId == raceId).ToList();
        // Resmi START: mesafenin ve (grup startı varsa) sporcuların resmi startlarının en erkeni — kronometrenin sıfır noktası.
        var starts = athletes.Select(a => a.OfficialStart).Append(race.GunTime).OfType<DateTime>().ToList();
        if (starts.Count == 0) return null;
        var f = starts.Min();
        var last = athletes.SelectMany(a => a.Passes.Select(p => p.Time).Concat(a.FinishTime is { } t ? [t] : []))
            .Where(t => t >= f).DefaultIfEmpty(f).Max();
        return (f, last > f ? last.AddMinutes(1) : f.AddHours(1));
    }

    /// <summary>Yeni yarış / mesafe yüklenir: saat resmi START'ta (00:00:00), oynatma durur.</summary>
    public void Load((DateTime From, DateTime To)? range)
    {
        Playing = false;
        HasRange = range is not null;
        From = range?.From ?? default;
        To = range?.To ?? default;
        Clock = From;
    }

    /// <summary>Oynat: sondaysa baştan başlar.</summary>
    public void Play()
    {
        if (!HasRange) return;
        if (AtEnd) Clock = From;
        Playing = true;
    }

    public void Pause() => Playing = false;

    /// <summary>Durdur: oynatma durur, saat resmi START'a (00:00:00) döner.</summary>
    public void Stop()
    {
        Playing = false;
        Clock = From;
    }

    /// <summary>Baştan başlat: saat resmi START'a döner ve oynatma başlar.</summary>
    public void Restart()
    {
        if (!HasRange) return;
        Clock = From;
        Playing = true;
    }

    public void SetSpeed(int speed)
    {
        if (!Speeds.Contains(speed)) throw new ArgumentOutOfRangeException(nameof(speed), "Oynatma hızı 1x, 2x, 5x, 10x, 20x ya da 50x olmalı.");
        Speed = speed;
    }

    /// <summary>Zaman çubuğu: 0 = resmi START, 1 = son geçiş (+1 dk). Oynatma durumu değişmez.</summary>
    public void Seek(double fraction)
    {
        if (!HasRange) return;
        Clock = From + TimeSpan.FromTicks((long)((To - From).Ticks * Math.Clamp(fraction, 0, 1)));
    }

    public void SeekTo(DateTime clock)
    {
        if (!HasRange) return;
        Clock = clock < From ? From : clock > To ? To : clock;
    }

    /// <summary>Ekran turu: oynatılıyorsa saat (gerçek geçen süre × hız) ilerler; sonda durur. Saat değiştiyse true.</summary>
    public bool Advance(TimeSpan real)
    {
        if (!Playing || !HasRange || real <= TimeSpan.Zero) return false;
        if (real > MaxStep) real = MaxStep;
        var next = Clock + TimeSpan.FromTicks(real.Ticks * Speed);
        if (next >= To)
        {
            next = To;
            Playing = false;
        }
        bool changed = next != Clock;
        Clock = next;
        return changed;
    }
}
