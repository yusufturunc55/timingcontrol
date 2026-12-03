namespace Timing.Racing;

/// <summary>Simülasyon yarışları için örnek mesafe, zaman noktası, reader ve sporcu üretir. Gerçek yarışlarda kullanılmaz.</summary>
public static class SampleData
{
    public sealed record Set(List<Race> Races, List<TimingPoint> Points, List<ReaderConfig> Readers, List<Athlete> Athletes, List<RaceGroup> Groups);

    private static readonly string[] MaleNames = ["Ahmet", "Mehmet", "Mustafa", "Ali", "Emre", "Burak", "Can", "Deniz", "Kerem", "Onur", "Serkan", "Tolga", "Yusuf", "Hakan", "Murat", "John", "Lukas", "Pierre", "Marco", "Kenji"];
    private static readonly string[] FemaleNames = ["Ayşe", "Fatma", "Zeynep", "Elif", "Merve", "Selin", "Derya", "Gizem", "İrem", "Seda", "Burcu", "Ebru", "Esra", "Pınar", "Aslı", "Emma", "Sofia", "Anna", "Marie", "Yuki"];
    private static readonly string[] LastNames = ["Yılmaz", "Kaya", "Demir", "Şahin", "Çelik", "Yıldız", "Öztürk", "Aydın", "Arslan", "Doğan", "Kılıç", "Aslan", "Çetin", "Kara", "Koç", "Kurt", "Özdemir", "Polat", "Güneş", "Aksoy", "Smith", "Müller", "Rossi", "Tanaka", "Kiplagat", "Bekele"];
    private static readonly string[] Countries = ["TUR", "TUR", "TUR", "TUR", "TUR", "TUR", "GER", "GBR", "FRA", "ITA", "NED", "USA", "RUS", "UKR", "BUL", "GRE"];
    private static readonly string[] EliteCountries = ["KEN", "ETH", "UGA", "TUR", "MAR", "BRN"];
    private static readonly string[] Clubs = ["", "", "", "İstanbul Koşu Kulübü", "Adım Adım", "Boğaz Koşucuları", "Maratoncular Derneği", "Kadıköy Atletizm", "Ankara Runners", "İzmir Koşu Grubu"];

    public static Set Generate(int athleteCount, int seed = 1)
    {
        var races = new List<Race>
        {
            new(1, "Marathon", 1, 42195, 1, null, 0),
            new(2, "Half Marathon", 2, 21097, 1, null, 0),
            new(3, "15.5K", 3, 15500, 1, null, 0),
            new(4, "10K", 4, 10000, 1, null, 0),
            new(7, "Unused", 7, 0, 1, null, 0),
        };
        // Yarış grupları parkurdan ayrıdır: Elite ve Wheelchair sporcuları Marathon parkurunda koşar.
        var groups = new List<RaceGroup> { new(1, "Genel", 1), new(2, "Elite", 2), new(3, "Wheelchair", 3) };
        // Start, her 5 km'de bir ara nokta ve finish: 10 zaman noktası.
        var points = new List<TimingPoint> { new(1, "Start", PointKind.Start, 1, 0) };
        for (int km = 5; km <= 40; km += 5) points.Add(new TimingPoint(points.Count + 1, km + "K", PointKind.Checkpoint, points.Count + 1, km * 1000));
        points.Add(new TimingPoint(points.Count + 1, "Finish", PointKind.Finish, points.Count + 1, 0));

        // 20 SANAL reader. Adresleri yoktur ("simülatör"); gerçek cihaz bilgisi uydurulmaz.
        (string Name, string Point)[] plan =
        [
            ("Start-1", "Start"), ("Start-2 (yedek)", "Start"), ("5K-1", "5K"), ("5K-2 (yedek)", "5K"), ("10K-1", "10K"), ("10K-2 (yedek)", "10K"),
            ("15K-1", "15K"), ("15K-2 (yedek)", "15K"), ("20K-1", "20K"), ("20K-2 (yedek)", "20K"), ("25K", "25K"), ("30K-1", "30K"), ("30K-2 (yedek)", "30K"),
            ("35K", "35K"), ("40K-1", "40K"), ("40K-2 (yedek)", "40K"), ("Finish-1", "Finish"), ("Finish-2 (yedek)", "Finish"), ("Finish-3", "Finish"), ("Finish-4 (yedek)", "Finish"),
        ];
        // Saha bilgisayarı adları da SANALDIR ("SIM-" önekli); IP adresi verilmez.
        var readers = plan.Select((p, i) =>
        {
            string point = p.Point.ToUpperInvariant();
            return new ReaderConfig(i + 1, p.Name, "simülatör", 0, points.First(x => x.Name == p.Point).Id, true,
                ComputerName: "SIM-PC-" + point);
        }).ToList();

        var random = new Random(seed);
        var athletes = new List<Athlete>(athleteCount);
        int elites = Math.Min(60, Math.Max(athleteCount >= 20 ? 3 : 0, athleteCount / 400));
        int wheel = Math.Min(25, Math.Max(athleteCount >= 20 ? 2 : 0, athleteCount / 1000));
        int rest = Math.Max(0, athleteCount - elites - wheel);
        int marathon = (int)(rest * 0.36);
        int half = (int)(rest * 0.30);
        int k15 = (int)(rest * 0.10);
        int k10 = rest - marathon - half - k15;

        // Göğüs numarası aralıkları mesafeye göre ayrılır.
        int id = 0;
        void Add(int raceId, int groupId, int count, int bibStart, bool elite)
        {
            for (int i = 0; i < count; i++)
            {
                id++;
                bool female = random.NextDouble() < (elite ? 0.4 : 0.32);
                string first = female ? FemaleNames[random.Next(FemaleNames.Length)] : MaleNames[random.Next(MaleNames.Length)];
                string last = LastNames[random.Next(LastNames.Length)];
                int age = elite ? random.Next(20, 38) : random.Next(18, 75);
                string country = elite ? EliteCountries[random.Next(EliteCountries.Length)] : Countries[random.Next(Countries.Length)];
                athletes.Add(new Athlete(
                    id,
                    (bibStart + i).ToString(),
                    ChipFor(id),
                    first,
                    last,
                    raceId,
                    country,
                    Clubs[random.Next(Clubs.Length)],
                    female ? "K" : "E",
                    AgeCategory(age),
                    null,
                    GroupId: groupId));
            }
        }

        Add(1, 2, elites, 1, true);
        Add(1, 3, wheel, 101, false);
        Add(1, 1, marathon, 1001, false);
        Add(2, 1, half, 200001, false);
        Add(3, 1, k15, 400001, false);
        Add(4, 1, k10, 500001, false);
        return new Set(races, points, readers, athletes, groups);
    }

    /// <summary>Sportag biçiminde ("058" ile başlayan 12 hex karakter) benzersiz sahte chip numarası.</summary>
    public static string ChipFor(int athleteId) => $"058{0x1000000 + athleteId:x7}{athleteId % 251:x2}";

    public static string AgeCategory(int age) => age switch
    {
        < 30 => "18-29",
        < 35 => "30-34",
        < 40 => "35-39",
        < 45 => "40-44",
        < 50 => "45-49",
        < 55 => "50-54",
        < 60 => "55-59",
        < 65 => "60-64",
        _ => "65+",
    };
}
