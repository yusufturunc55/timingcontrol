using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Timing.App.Tracking;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Revizyon 83: parkur üzerindeki işaretçi (sporcu ya da sanal rekor koşucusu). Renk fiziksel reader durumundan BAĞIMSIZDIR.</summary>
public sealed record CourseMarker(string Key, string Label, string Sub, double Meters, Brush Fill, bool Uncertain, string Tip);

/// <summary>
/// Revizyon 83: Parkur Takibi çizimi. GPX varsa gerçek parkur geometrisi (resmi metre → GPX metresi, tur katlamalı); yoksa ŞEMATİK düz çizgi
/// (koordinat uydurulmaz). Fare tekerleği yakınlaştırır, sürükleme kaydırır, çift tıklama işaretçinin <see cref="MarkerDoubleClick"/> olayını
/// verir. Etiketler çakışmasın diye şeritlere dağıtılır. Yalnızca çizim — veri değiştirmez.
/// </summary>
public sealed class CourseCanvas : FrameworkElement
{
    private GpxCourse? _gpx;
    private GpxFit? _fit;
    private LocalProjection? _proj;
    private List<Point> _world = [];
    private Rect _worldBounds;
    private double _raceMeters = 1, _lapMeters = 1;
    private IReadOnlyList<TrackPoint> _points = [];
    private IReadOnlyList<CourseMarker> _markers = [];
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragFrom;
    private Vector _panAtDrag;
    private readonly List<(CourseMarker M, Rect Hit)> _hits = [];
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface FaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public event Action<CourseMarker>? MarkerDoubleClick;

    public bool AutoFocus { get; set; } = true;
    /// <summary>
    /// Revizyon 89: tam ekran yayın görünümü — parkurun altındaki teknik açıklama (GPX / şematik) yazılmaz, işaretçi ve etiketler <see cref="Scale"/>
    /// kadar büyür, etiketler çizim alanının dışına taşmaz.
    /// </summary>
    public bool Broadcast { get; set; }
    /// <summary>Revizyon 89: işaretçi / etiket / nokta yazısı büyütmesi (1 = normal pencere).</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Tanılama: son çizimde parkur altına teknik açıklama yazıldı mı.</summary>
    public bool FooterTextDrawn { get; private set; }
    public bool IsSchematic => _gpx is null;
    /// <summary>Tanılama: son çizimde etiketlerin ekran dikdörtgenleri (çakışma denetimi).</summary>
    public IReadOnlyList<(string Key, Rect Label)> LastLabels => _lastLabels;
    private readonly List<(string Key, Rect Label)> _lastLabels = [];
    /// <summary>Tanılama (Revizyon 89): etiket bağlantı çizgileri (işaretçi → etiket).</summary>
    public IReadOnlyList<(string Key, Point From, Point To)> LastLeaders => _lastLeaders;
    private readonly List<(string Key, Point From, Point To)> _lastLeaders = [];
    public int DrawnMarkers => _hits.Count;

    public CourseCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        Cursor = Cursors.Hand;
    }

    /// <summary>Parkuru kurar. GPX null → şematik.</summary>
    public void SetCourse(TrackRace race, GpxCourse? gpx)
    {
        _gpx = gpx;
        _raceMeters = Math.Max(1, race.Meters);
        _lapMeters = Math.Max(1, race.LapMeters);
        _points = race.Points;
        _fit = gpx is null ? null : GpxFit.Of(gpx, race.Meters, race.Laps);
        _world.Clear();
        if (gpx is not null)
        {
            _proj = new LocalProjection(gpx.Points);
            foreach (var p in gpx.Points)
            {
                var (x, y) = _proj.Project(p);
                _world.Add(new Point(x, -y));
            }
        }
        else
        {
            _proj = null;
            _world.Add(new Point(0, 0));
            _world.Add(new Point(_lapMeters, 0));
        }
        double minX = _world.Min(p => p.X), maxX = _world.Max(p => p.X), minY = _world.Min(p => p.Y), maxY = _world.Max(p => p.Y);
        _worldBounds = new Rect(new Point(minX, minY), new Point(maxX, maxY));
        ResetView();
    }

    public void SetMarkers(IReadOnlyList<CourseMarker> markers)
    {
        _markers = markers;
        if (AutoFocus) FocusTop();
        InvalidateVisual();
    }

    public void ResetView()
    {
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }

    /// <summary>Otomatik odak: ilk üç (yarış dışı rekor koşucuları hariç) görünür kalacak şekilde yakınlaştırır.</summary>
    public void FocusTop()
    {
        var top = _markers.Where(m => m.Key.StartsWith("a:", StringComparison.Ordinal)).ToList();
        if (top.Count == 0 || ActualWidth <= 0)
        {
            _zoom = 1;
            _pan = default;
            return;
        }
        var pts = top.Select(m => World(m.Meters)).ToList();
        var r = new Rect(pts[0], pts[0]);
        foreach (var p in pts) r.Union(p);
        double span = Math.Max(Math.Max(r.Width, r.Height), Math.Max(_worldBounds.Width, _worldBounds.Height) * 0.12);   // en az parkurun %12'si
        double baseSpan = Math.Max(_worldBounds.Width, _worldBounds.Height);
        _zoom = Math.Clamp(baseSpan / (span * 1.6), 1, 40);
        var center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        _zoom = Math.Max(1, _zoom);
        _pan = default;
        var s = ToScreen(center);
        _pan = new Vector(ActualWidth / 2 - s.X, ActualHeight * 0.55 - s.Y);
    }

    // ---------- koordinatlar ----------
    private Point World(double officialMeters)
    {
        if (_gpx is not null && _fit is not null)
        {
            var g = _gpx.At(_fit.ToGpx(officialMeters));
            var (x, y) = _proj!.Project(g);
            return new Point(x, -y);
        }
        double m = officialMeters >= _raceMeters ? _lapMeters : officialMeters % _lapMeters;
        return new Point(m, 0);
    }

    private const double Pad = 60;
    private double LabelRoom => 90 * Scale;

    private Point ToScreen(Point w)
    {
        double bw = Math.Max(_worldBounds.Width, 1), bh = Math.Max(_worldBounds.Height, 1);
        double pad = Pad * Math.Min(Scale, 1.6);
        double availW = Math.Max(10, ActualWidth - 2 * pad), availH = Math.Max(10, ActualHeight - 2 * pad - LabelRoom);
        double k = IsSchematic ? availW / bw : Math.Min(availW / bw, availH / bh);
        double ox = pad + (availW - bw * k) / 2, oy = pad + LabelRoom + (availH - (IsSchematic ? 0 : bh * k)) / 2;
        var p = new Point(ox + (w.X - _worldBounds.X) * k, oy + (w.Y - _worldBounds.Y) * k);
        // kullanıcı yakınlaştırması görünüm ortasına göre
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        return new Point(cx + (p.X - cx) * _zoom + _pan.X, cy + (p.Y - cy) * _zoom + _pan.Y);
    }

    // ---------- fare ----------
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var at = e.GetPosition(this);
        double old = _zoom;
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.25 : 0.8), 0.5, 80);
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        // imleç altındaki nokta yerinde kalsın
        double f = _zoom / old;
        _pan = new Vector(at.X - cx - (at.X - cx - _pan.X) * f, at.Y - cy - (at.Y - cy - _pan.Y) * f);
        AutoFocus = false;
        AutoFocusChanged?.Invoke();
        InvalidateVisual();
        e.Handled = true;
    }

    public event Action? AutoFocusChanged;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (e.ClickCount == 2 && HitMarker(e.GetPosition(this)) is { } m)
        {
            MarkerDoubleClick?.Invoke(m);
            e.Handled = true;
            return;
        }
        _dragFrom = e.GetPosition(this);
        _panAtDrag = _pan;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragFrom = null;
        ReleaseMouseCapture();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_dragFrom is { } from && e.LeftButton == MouseButtonState.Pressed)
        {
            var d = at - from;
            if (d.Length > 3 && AutoFocus)
            {
                AutoFocus = false;
                AutoFocusChanged?.Invoke();
            }
            _pan = _panAtDrag + d;
            InvalidateVisual();
            return;
        }
        if (HitMarker(at) is { } m)
        {
            _tip.Content = m.Tip;
            _tip.IsOpen = true;
        }
        else
        {
            _tip.IsOpen = false;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e) => _tip.IsOpen = false;

    private CourseMarker? HitMarker(Point p) => _hits.LastOrDefault(h => h.Hit.Contains(p)).M;

    /// <summary>Tanılama: işaretçinin ekran konumu.</summary>
    public Point? MarkerScreen(string key) => _markers.FirstOrDefault(m => m.Key == key) is { } m ? ToScreen(World(m.Meters)) : null;

    /// <summary>Tanılama (Revizyon 89): START ve FINISH noktalarının ekran konumu.</summary>
    public (Point Start, Point Finish)? EndsScreen() => _world.Count < 2 ? null : (ToScreen(World(0)), ToScreen(World(_raceMeters)));

    // ---------- çizim ----------
    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Theme.DarkBrush("BgBrush"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        _hits.Clear();
        _lastLabels.Clear();
        _lastLeaders.Clear();
        if (_world.Count < 2) return;

        // parkur çizgisi
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(ToScreen(_world[0]), false, false);
            g.PolyLineTo([.. _world.Skip(1).Select(ToScreen)], true, true);
        }
        geo.Freeze();
        double z = Scale;
        FooterTextDrawn = false;
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3A)), 16 * Math.Min(z, 1.8)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        dc.DrawGeometry(null, new Pen(Theme.DarkBrush("AccentBrush"), 5 * Math.Min(z, 1.8)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);

        // km işaretleri (şematikte)
        var muted = Theme.DarkBrush("MutedBrush");
        if (IsSchematic)
        {
            double step = _lapMeters > 30000 ? 5000 : _lapMeters > 8000 ? 2000 : _lapMeters > 3000 ? 1000 : 500;
            for (double m = step; m < _lapMeters; m += step)
            {
                // kontrol noktasının yanına düşen km yazısı noktanın adıyla çakışır: yazılmaz
                if (_points.Any(pt => pt.Role is not (PointKind.Start or PointKind.Finish) && Math.Abs(pt.Meters - m) < step * 0.3)) continue;
                var p = ToScreen(new Point(m, 0));
                dc.DrawLine(new Pen(muted, 1), new Point(p.X, p.Y + 10), new Point(p.X, p.Y + 18));
                Text(dc, (m / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " km", p.X, p.Y + 20 * z, 11 * z, muted, dpi, center: true);
            }
        }

        // sabit noktalar: START, FINISH, kontrol noktaları
        var text = Theme.DarkBrush("TextBrush");
        foreach (var pt in _points)
        {
            double m = pt.Role == PointKind.Start ? 0 : pt.Role == PointKind.Finish && pt.Meters <= 0 ? _raceMeters : pt.Meters;
            var p = ToScreen(World(m));
            bool sf = pt.Role is PointKind.Start or PointKind.Finish;
            dc.DrawEllipse(sf ? Brushes.White : Theme.DarkBrush("Panel2Brush"), new Pen(sf ? Theme.DarkBrush("AccentBrush") : text, 2), p, (sf ? 8 : 6) * z, (sf ? 8 : 6) * z);
            string name = pt.Role == PointKind.Start ? "START" : pt.Role == PointKind.Finish && m >= _raceMeters ? "FINISH" : pt.Name;
            Text(dc, name, p.X, p.Y + 22 * z, (sf ? 13 : 11.5) * z, sf ? text : muted, dpi, center: true, bold: sf);
        }

        // işaretçiler + etiket şeritleri (çakışmasız)
        var placed = new List<Rect>();
        // Yayın görünümünde en öndeki sporcu (en büyük metre) önce yerleşir; çakışan etiket önce aynı şeritte sola kaydırılır — bağlantı
        // çizgileri diğer etiketlerin içinden geçmez.
        var order = _markers.OrderBy(m => m.Key.StartsWith("r:", StringComparison.Ordinal) ? 0 : 1);
        foreach (var mk in Broadcast ? order.ThenByDescending(m => m.Meters) : order.ThenBy(m => m.Meters))
        {
            var p = ToScreen(World(mk.Meters));
            double r = (mk.Key.StartsWith("r:", StringComparison.Ordinal) ? 11 : 13) * z;
            var ring = new Pen(Brushes.White, 2.5);
            if (mk.Uncertain) ring = new Pen(Brushes.White, 2) { DashStyle = DashStyles.Dash };
            dc.DrawEllipse(mk.Fill, ring, p, r, r);
            Text(dc, mk.Label.Length <= 3 ? mk.Label : mk.Label[..1], p.X, p.Y - 8 * z, 12 * z, Brushes.Black, dpi, center: true, bold: true);

            var ft = Format(mk.Sub.Length > 0 ? mk.Label + "  " + mk.Sub : mk.Label, 13.5 * z, text, dpi, true);
            double w = ft.Width + 16 * z, h = ft.Height + 8 * z;
            Rect box = default;
            // Etiket şeritleri: önce işaretçinin üstünde; çizim alanının üstüne taşacaksa (yayın görünümü, GPX'in üst kenarı) altında.
            bool found = false;
            foreach (int dir in new[] { -1, 1 })
            {
                for (int lane = 0; lane < 12 && !found; lane++)
                {
                    double dy = (30 * z) + lane * (h + 4);
                    box = dir < 0 ? new Rect(p.X - w / 2, p.Y - dy - h, w, h) : new Rect(p.X - w / 2, p.Y + dy, w, h);
                    if (box.X < 2) box.X = 2;
                    if (box.Right > ActualWidth - 2) box.X = Math.Max(2, ActualWidth - 2 - w);
                    bool inside = !Broadcast || (box.Top >= 2 && box.Bottom <= ActualHeight - 2);
                    if (inside && !placed.Any(b => b.IntersectsWith(box))) found = true;
                    else if (inside && Broadcast)
                    {
                        // aynı şeritte, çakışan etiketlerin soluna kaydır (işaretçiden en çok 2,5 etiket genişliği uzağa)
                        var slid = box;
                        for (int k = 0; k < 6 && placed.Where(b => b.IntersectsWith(slid)).Select(b => (Rect?)b).FirstOrDefault() is { } other; k++) slid.X = other.Left - 6 - w;
                        if (slid.X >= 2 && p.X - slid.Right <= 2.5 * w && !placed.Any(b => b.IntersectsWith(slid)))
                        {
                            box = slid;
                            found = true;
                        }
                    }
                }
                if (found) break;
            }
            placed.Add(box);
            // bağlantı çizgisi: işaretçiden etiketin yakın kenarına
            bool above = box.Bottom <= p.Y;
            var from = new Point(p.X, above ? p.Y - r : p.Y + r);
            var to = new Point(Math.Clamp(p.X, box.Left + 4, box.Right - 4), above ? box.Bottom : box.Top);
            dc.DrawLine(new Pen(mk.Fill, 2), from, to);
            _lastLeaders.Add((mk.Key, from, to));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x21, 0x28)), new Pen(mk.Fill, 2), box, 5, 5);
            dc.DrawText(ft, new Point(box.X + 8 * z, box.Y + 4 * z));
            var hit = new Rect(p.X - r - 3, p.Y - r - 3, 2 * r + 6, 2 * r + 6);
            hit.Union(box);
            _hits.Add((mk, hit));
            _lastLabels.Add((mk.Key, box));
        }

        if (Broadcast) return;   // Revizyon 89: yayın görünümünde teknik açıklama yok
        FooterTextDrawn = true;
        if (IsSchematic) Text(dc, "Şematik parkur (GPX yüklenmedi) — konumlar resmi metrelere göre", 12, ActualHeight - 22, 11, muted, dpi);
        else if (_fit is { } f) Text(dc, "GPX parkur — " + f.Text, 12, ActualHeight - 22, 11, f.Warning ? Theme.DarkBrush("AmberBrush") : muted, dpi);
    }

    private static FormattedText Format(string s, double size, Brush b, double dpi, bool bold) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? FaceBold : Face, size, b, dpi);

    private static void Text(DrawingContext dc, string s, double x, double y, double size, Brush b, double dpi, bool center = false, bool bold = false)
    {
        var ft = Format(s, size, b, dpi, bold);
        dc.DrawText(ft, new Point(center ? x - ft.Width / 2 : x, y));
    }
}
