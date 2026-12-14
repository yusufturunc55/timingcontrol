using System.Globalization;
using System.Xml;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: coğrafi nokta (WGS84 derece).</summary>
public readonly record struct GeoPoint(double Lat, double Lon);

/// <summary>
/// Revizyon 83: GPX parkur geometrisi. Noktalar dosyadaki SIRAYLA (iz / rota) birleştirilir; konum her zaman parkur boyunca alınan mesafeyle
/// bulunur (en yakın nokta araması YOK) — böylece gidiş-dönüş, tur ve kendi üzerinden geçen güzergâhlarda sporcu doğru kola yerleşir.
/// Sahte coğrafi konum üretilmez: GPX yoksa bu sınıf kullanılmaz, ekran şematik çizgi gösterir.
/// </summary>
public sealed class GpxCourse
{
    private const double EarthRadius = 6_371_008.8;
    private readonly GeoPoint[] _points;
    private readonly double[] _cum;

    private GpxCourse(GeoPoint[] points)
    {
        _points = points;
        _cum = new double[points.Length];
        for (int i = 1; i < points.Length; i++) _cum[i] = _cum[i - 1] + Haversine(points[i - 1], points[i]);
    }

    public IReadOnlyList<GeoPoint> Points => _points;

    /// <summary>GPX çizgisinin uzunluğu (metre, büyük daire).</summary>
    public double Length => _cum[^1];

    /// <summary>Başlangıç ile bitiş arası düz uzaklık (metre) — gidiş-dönüş / tur parkurunda küçüktür.</summary>
    public double StartFinishGap => Haversine(_points[0], _points[^1]);

    /// <summary>GPX'i okur (trk/trkseg/trkpt, yoksa rte/rtept). Geçersiz / 2 noktadan az dosya: <see cref="InvalidDataException"/>.</summary>
    public static GpxCourse Parse(Stream stream)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            try
            {
                doc.Load(reader);
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException("GPX dosyası okunamadı (geçersiz XML): " + ex.Message, ex);
            }
        }
        var list = Read(doc, "trkpt");
        if (list.Count < 2) list = Read(doc, "rtept");
        if (list.Count < 2) throw new InvalidDataException("GPX dosyasında parkur çizgisi yok (en az 2 iz / rota noktası gerekir).");
        // Ardışık aynı noktalar (cihaz beklemesi) uzunluğu değiştirmez ama kaldırılır.
        var clean = new List<GeoPoint> { list[0] };
        foreach (var p in list.Skip(1))
        {
            if (p != clean[^1]) clean.Add(p);
        }
        if (clean.Count < 2) throw new InvalidDataException("GPX dosyasındaki bütün noktalar aynı konumda.");
        return new GpxCourse([.. clean]);
    }

    public static GpxCourse FromPoints(IEnumerable<GeoPoint> points)
    {
        var arr = points.ToArray();
        if (arr.Length < 2) throw new ArgumentException("En az iki nokta gerekir.", nameof(points));
        return new GpxCourse(arr);
    }

    private static List<GeoPoint> Read(XmlDocument doc, string local)
    {
        var list = new List<GeoPoint>();
        foreach (XmlNode n in doc.GetElementsByTagName("*"))
        {
            if (n.LocalName != local || n.Attributes is null) continue;
            if (!double.TryParse(n.Attributes["lat"]?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)
                || !double.TryParse(n.Attributes["lon"]?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)) continue;
            if (lat is < -90 or > 90 || lon is < -180 or > 180) throw new InvalidDataException($"GPX'te geçersiz koordinat: {lat}, {lon}.");
            list.Add(new GeoPoint(lat, lon));
        }
        return list;
    }

    /// <summary>GPX çizgisi boyunca <paramref name="meters"/> uzaklıktaki konum (0 ile uzunluk arasına sıkıştırılır).</summary>
    public GeoPoint At(double meters)
    {
        if (meters <= 0) return _points[0];
        if (meters >= Length) return _points[^1];
        int i = Array.BinarySearch(_cum, meters);
        if (i >= 0) return _points[i];
        i = ~i;   // _cum[i-1] < meters < _cum[i]
        double seg = _cum[i] - _cum[i - 1];
        double f = seg <= 0 ? 0 : (meters - _cum[i - 1]) / seg;
        var a = _points[i - 1];
        var b = _points[i];
        return new GeoPoint(a.Lat + (b.Lat - a.Lat) * f, a.Lon + (b.Lon - a.Lon) * f);
    }

    public static double Haversine(GeoPoint a, GeoPoint b)
    {
        double dLat = (b.Lat - a.Lat) * Math.PI / 180, dLon = (b.Lon - a.Lon) * Math.PI / 180;
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(a.Lat * Math.PI / 180) * Math.Cos(b.Lat * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}

/// <summary>Revizyon 83: GPX uzunluğu ile resmi mesafe karşılaştırması ve resmi metrenin GPX üzerindeki karşılığı.</summary>
public sealed record GpxFit(double GpxMeters, double OfficialMeters, int Laps, bool PerLap, double Scale, double DiffPercent, string Text)
{
    /// <summary>
    /// Resmi parkur metresini GPX çizgisi metresine çevirir. Kontrol noktalarının RESMİ metreleri esastır: GPX'in ölçüm farkı orantılı
    /// dağıtılır (FINISH her zaman GPX sonunda). Tur parkurunda GPX tek turu çiziyorsa metre tur uzunluğuna göre katlanır.
    /// </summary>
    public double ToGpx(double officialMeters)
    {
        double m = Math.Clamp(officialMeters, 0, OfficialMeters);
        if (PerLap)
        {
            double lap = OfficialMeters / Laps;
            double inLap = m >= OfficialMeters ? lap : m % lap;
            return inLap * Scale;
        }
        return m * Scale;
    }

    /// <summary>Fark %3'ü aşıyorsa uyarı (ölçüm / çizim farkı); %15'i aşıyorsa GPX bu mesafeye ait olmayabilir.</summary>
    public bool Warning => Math.Abs(DiffPercent) > 3;
    public bool Suspicious => Math.Abs(DiffPercent) > 15;

    public static GpxFit Of(GpxCourse gpx, double officialMeters, int laps)
    {
        if (officialMeters <= 0) throw new InvalidOperationException("Mesafenin resmi uzunluğu tanımlı değil; GPX ile eşleştirilemez.");
        laps = Math.Max(1, laps);
        double len = gpx.Length;
        bool perLap = laps > 1 && Math.Abs(len - officialMeters / laps) < Math.Abs(len - officialMeters);
        double reference = perLap ? officialMeters / laps : officialMeters;
        double diff = (len - reference) / reference * 100;
        string text = $"GPX {len / 1000:0.000} km, resmi {(perLap ? "tur" : "mesafe")} {reference / 1000:0.000} km (fark %{diff:+0.0;-0.0;0.0})"
                      + (perLap ? $"; GPX tek tur, {laps} tur" : "")
                      + (Math.Abs(diff) > 15 ? " — GPX bu mesafeye ait olmayabilir" : Math.Abs(diff) > 3 ? " — kontrol noktaları resmi metrelerle orantılı yerleştirildi" : "");
        return new GpxFit(len, officialMeters, laps, perLap, len / reference, diff, text);
    }
}

/// <summary>Revizyon 83: çizim için düzlem izdüşümü (eşdikdörtgen, parkur merkezinde; metre). Harita servisi / internet gerekmez.</summary>
public sealed class LocalProjection
{
    private readonly double _lat0, _lon0, _cos;

    public LocalProjection(IEnumerable<GeoPoint> points)
    {
        var list = points.ToList();
        _lat0 = list.Average(p => p.Lat);
        _lon0 = list.Average(p => p.Lon);
        _cos = Math.Cos(_lat0 * Math.PI / 180);
    }

    /// <summary>Doğu (x) / kuzey (y) metre.</summary>
    public (double X, double Y) Project(GeoPoint p) =>
        ((p.Lon - _lon0) * Math.PI / 180 * 6_371_008.8 * _cos, (p.Lat - _lat0) * Math.PI / 180 * 6_371_008.8);
}
