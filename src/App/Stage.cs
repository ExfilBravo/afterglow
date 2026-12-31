using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow;

/// <summary>A live drawing of the PC. Every fan, stick and key shows the colours being sent to it.</summary>
public sealed class Stage : FrameworkElement
{
    enum Kind { Fan, Strip, Stick, Keys }
    /// <summary>One thing in the picture. Zone is null while nothing is known to light it.</summary>
    sealed record Spot(Zone? Zone, Kind Kind, string Name, Rect Box)
    {
        public Rect[] Keys = [];
        public Point[] Path = [];
        public Part? Part;
        public int First; // which fan of a chain
        /// <summary>Lays the flat Box onto its surface in the 3D picture.</summary>
        public Matrix Turn = Matrix.Identity;
        public Point On(Point p) => Turn.Transform(p);
        public Rect Seen => Rect.Transform(Box, Turn);
    }

    static readonly (Part Part, string Name)[] Names = [(Part.Front, "Front fans"), (Part.Cpu, "CPU fan"), (Part.Rear, "Rear fan"), (Part.Strip, "Light strip")];
    public static string NameOf(Part part) => Names.First(n => n.Part == part).Name;

    const int Cell = 8; // the glow is worked out on a coarse grid and stretched, which blurs it for free
    Model? _model;
    readonly DrawingVisual _still = new(), _lit = new(), _marks = new();
    readonly Dictionary<int, (Brush Fill, Pen Line)> _paint = [];
    readonly List<Spot> _spots = [];
    WriteableBitmap? _glow;
    float[] _light = [];
    int[] _pixels = [];
    float[] _grain = []; // hides the steps between very faint shades
    int _gw, _gh;
    double _thick = 6;
    string? _selected;
    Spot? _hover;

    public Engine? Engine { get; set; }
    public Func<Zone, ZoneSetting>? Setting { get; set; }
    /// <summary>The light clicked, or null for a part no port has been matched to.</summary>
    public event Action<string?>? Picked;

    /// <summary>While ports are being matched, only parts already matched are lit.</summary>
    public bool Guiding { get; set; }

    public string? Selected { get => _selected; set { _selected = value; Marks(); } }

    public Stage()
    {
        AddVisualChild(_still);
        AddVisualChild(_lit);
        AddVisualChild(_marks);
        RenderOptions.SetBitmapScalingMode(_lit, BitmapScalingMode.Linear);
        SizeChanged += (_, _) => Rebuild();
        ClipToBounds = true;
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int i) => i == 0 ? _still : i == 1 ? _lit : _marks;
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnMouseMove(MouseEventArgs e) => Hover(At(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => Hover(null);
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (At(e.GetPosition(this)) is { } s) Picked?.Invoke(s.Part == null || Matched(s) ? s.Zone?.Id : null); }

    Spot? At(Point p) => _spots.LastOrDefault(s =>
    {
        if (s.Kind == Kind.Strip) return Enumerable.Range(1, s.Path.Length - 1).Any(i => Gap(p, s.Path[i - 1], s.Path[i]) < 9);
        var back = s.Turn;
        back.Invert();
        var flat = back.Transform(p);
        return s.Kind == Kind.Fan ? (flat - Mid(s.Box)).Length <= s.Box.Width / 2 : Rect.Inflate(s.Box, 4, 4).Contains(flat);
    });

    static double Gap(Point p, Point a, Point b)
    {
        var along = b - a;
        double t = Math.Clamp((p - a) * along / Math.Max(1e-6, along.LengthSquared), 0, 1);
        return (p - (a + along * t)).Length;
    }

    bool Matched(Spot s) => s.Zone != null && Setting?.Invoke(s.Zone).Parts?.Contains(s.Part!.Value) == true;

    void Hover(Spot? s)
    {
        if (s == _hover) return;
        _hover = s;
        Cursor = s == null ? null : Cursors.Hand;
        Marks();
    }

    /// <summary>Works out where everything sits. Needed when lights come or go, on resize and on a theme change.</summary>
    public void Rebuild()
    {
        _spots.Clear();
        _paint.Clear();
        _hover = null;
        double w = ActualWidth, h = ActualHeight;
        if (Engine == null || Setting == null || w < 80 || h < 80) return;
        var zones = Engine.Zones.OrderBy(z => z.Id, StringComparer.Ordinal).ToList();
        var ports = zones.Where(z => !z.Fixed).ToList();
        var sticks = zones.Where(z => z.Fixed && z.Points == null).ToList();
        var keys = zones.Where(z => z.Points != null).ToList();

        const double pad = 18, label = 26;
        bool tower = ports.Count + sticks.Count > 0;
        double tall = !tower ? 0 : Math.Max(40, Math.Min(h - pad * 2 - label, (w - pad * 2) * (keys.Count > 0 ? 0.56 : 1) / Model.Aspect)), broad = tall * Model.Aspect;

        // The keyboard lies on the desk beside it, turned a little and tipped away.
        const double turn = 17 * Math.PI / 180, tip = 0.66;
        var desk = new Matrix(Math.Cos(turn), -Math.Sin(turn) * tip * 0.8, Math.Sin(turn), Math.Cos(turn) * tip, 0, 0);
        const double rim = 0.55, boardW = KeyLayout.Width + rim * 2, boardH = KeyLayout.Height + rim * 2;
        var seen = Rect.Transform(new Rect(0, 0, boardW, boardH), desk);
        double key = keys.Count == 0 ? 0 : Math.Max(2, Math.Min(Math.Min(w - broad - pad * (tower ? 2.4 : 2), tower ? broad * 1.2 : 620) / seen.Width, (h - pad * 2 - label) / seen.Height));
        double left = Math.Max(pad, (w - broad - seen.Width * key - (tower && key > 0 ? pad * 0.4 : 0)) / 2), top = Math.Max(pad * 0.7, (h - tall - label) / 2);
        _model = tower ? new(new(left, top), tall) : null;
        _thick = Math.Max(3, tall * 0.0105);

        if (_model is { } m)
        {
            // Until a port is matched to a part, show it with a port that hasn't been: they all run the same pattern.
            var spare = Guiding ? null : ports.Where(z => Setting(z) is { On: true, Parts: null }).MaxBy(z => Setting(z).Leds);
            Zone? Lit(Part part) => ports.FirstOrDefault(z => Setting(z).Parts?.Contains(part) == true) ?? spare;
            void Fan(Part part, double x, double y, double z, double r, int first = 0) =>
                _spots.Add(new(Lit(part), Kind.Fan, NameOf(part), new(-r * m.Size, -r * m.Size, r * 2 * m.Size, r * 2 * m.Size)) { Part = part, First = first, Turn = m.FacingFront(x, y, z) });
            Fan(Part.Rear, 0.05, 0.25, 0.25, 0.115);
            Fan(Part.Cpu, 0.375, 0.3, 0.27, 0.125);
            for (int i = 0; i < sticks.Count; i++)
                _spots.Add(new(sticks[i], Kind.Stick, sticks[i].Name, new(-0.012 * m.Size, -0.15 * m.Size, 0.024 * m.Size, 0.3 * m.Size)) { Turn = m.FacingGlass(0.515 + i * 0.05, 0.29, Model.Deep - 0.13) });
            // In the photo the lowest front fan and the top of the strip carry the first LEDs.
            for (int i = 0; i < 3; i++) Fan(Part.Front, 0.855, 0.805 - i * 0.29, 0.235, 0.138, i);
            Point[] path = [m.At(0.895, 0.14, 0.02), m.At(0.895, 0.79, 0.02), m.At(0.85, 0.83, 0.02), m.At(0.05, 0.83, 0.02)];
            _spots.Add(new(Lit(Part.Strip), Kind.Strip, "Light strip", default) { Part = Part.Strip, Path = path });
        }
        foreach (var k in keys)
        {
            var on = desk;
            // Sits level with the bottom of the case.
            on.Translate(tower ? left + broad + pad * 0.4 : left, (tower ? top + tall - seen.Height * key : (h - seen.Height * key) / 2) - seen.Y * key - key * 0.7);
            var r = new Rect(0, 0, boardW * key, boardH * key);
            _spots.Add(new(k, Kind.Keys, k.Name, r) { Turn = on, Keys = k.Caps != null ? Real(k.Caps, Rect.Inflate(r, -rim * key, -rim * key)) : Caps(k.Points!, Rect.Inflate(r, -rim * key, -rim * key)) });
        }

        using (var d = _still.RenderOpen())
        {
            var line = new Pen(Theme.Brush("CaseLine"), 1) { LineJoin = PenLineJoin.Round };
            if (_model != null) Still(d, _model, line);
            foreach (var s in _spots)
            {
                if (s.Kind == Kind.Strip) d.DrawGeometry(null, new Pen(Theme.Brush("Fan"), _thick + 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Run(s.Path));
                if (s.Kind != Kind.Keys) continue;
                // The body of the keyboard: a slab with a front edge.
                double lift = key * 0.7;
                for (int i = (int)lift; i >= 0; i--)
                {
                    d.PushTransform(new TranslateTransform(0, i));
                    d.PushTransform(new MatrixTransform(s.Turn));
                    d.DrawRoundedRectangle(i == 0 ? Theme.Brush("Fan") : Theme.Brush("Case"), i == 0 || i == (int)lift ? line : null, s.Box, key * 0.5, key * 0.5);
                    d.Pop();
                    d.Pop();
                }
            }
        }

        _gw = (int)Math.Ceiling(w / Cell);
        _gh = (int)Math.Ceiling(h / Cell);
        _glow = new(_gw, _gh, 96, 96, PixelFormats.Pbgra32, null);
        _light = new float[_gw * _gh * 4];
        _pixels = new int[_gw * _gh];
        var dice = new Random(1);
        _grain = [.. Enumerable.Range(0, _pixels.Length).Select(_ => dice.NextSingle())];
        Marks();
        Draw();
    }

    static Geometry Run(Point[] path)
    {
        var g = new StreamGeometry();
        using (var x = g.Open()) { x.BeginFigure(path[0], false, false); x.PolyLineTo(path[1..], true, true); }
        g.Freeze();
        return g;
    }

    static Brush Shade(string from, string to, double k)
    {
        Color a = Theme.Get(from), b = Theme.Get(to);
        byte M(byte x, byte y) => (byte)(x + (y - x) * k);
        var s = new SolidColorBrush(Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B)));
        s.Freeze();
        return s;
    }

    /// <summary>Everything that doesn't light up, from the back of the case to the front.</summary>
    void Still(DrawingContext d, Model m, Pen line)
    {
        const double L = Model.Long, W = Model.Deep;
        Brush inside = Theme.Brush("Case"), dark = Shade("Case", "Fan", 0.5), solid = Theme.Brush("Fan"), light = Theme.Brush("Blade"), blade = Theme.Brush("Blade");
        // Shadow on the desk, then the inside seen through the glass: far wall, back wall.
        d.DrawGeometry(new SolidColorBrush(Colors.Black) { Opacity = Theme.Dark ? 0.35 : 0.07 }, null, Model.Outline(m.At(-0.03, 1.03, -0.05), m.At(L + 0.03, 1.03, -0.05), m.At(L + 0.1, 1.03, W + 0.05), m.At(L * 0.5, 1.03, W + 0.05)));
        m.Face(d, inside, line, (0, 0, W), (L, 0, W), (L, 1, W), (0, 1, W));
        m.Face(d, dark, line, (0, 0, 0), (0, 0, W), (0, 1, W), (0, 1, 0));
        m.Face(d, dark, line, (0.07, 0.05, W - 0.005), (0.69, 0.05, W - 0.005), (0.69, 0.8, W - 0.005), (0.07, 0.8, W - 0.005)); // motherboard
        m.Block(d, light, solid, dark, line, 0.1, 0.17, 0.1, 0.42, W - 0.07, W);                 // cover over the back sockets
        m.Block(d, light, solid, dark, line, 0.2, 0.52, 0.045, 0.085, W - 0.05, W);              // heatsink along the top
        for (int i = 0; i < 2; i++) m.Block(d, light, solid, dark, line, 0.12, 0.6, 0.62 + i * 0.09, 0.632 + i * 0.09, W - 0.02, W); // card slots

        void Frame(Part part, double x, double y, double z, double r)
        {
            m.Block(d, light, dark, solid, line, x - 0.045, x, y - r, y + r, z - r, z + r);
            foreach (var s in _spots.Where(s => s.Part == part && s.Kind == Kind.Fan && Math.Abs(s.On(new()).Y - m.At(x, y, z).Y) < 1))
            {
                d.PushTransform(new MatrixTransform(s.Turn));
                double R = s.Box.Width / 2;
                d.DrawEllipse(inside, line, new(), R * 0.97, R * 0.97);
                for (int b = 0; b < 7; b++) d.DrawGeometry(blade, null, Blade(new(), R * 0.93, b * 360 / 7.0));
                d.Pop();
            }
        }
        Frame(Part.Rear, 0.05, 0.25, 0.25, 0.12);
        // Tower cooler: a stack of fins with its fan on the front.
        m.Block(d, light, solid, dark, line, 0.235, 0.33, 0.165, 0.435, 0.14, 0.4);
        for (int i = 1; i < 14; i++) d.DrawLine(line, m.At(0.235, 0.165 + i * 0.0193, 0.14), m.At(0.33, 0.165 + i * 0.0193, 0.14));
        Frame(Part.Cpu, 0.375, 0.3, 0.27, 0.13);
        for (int i = 0; i < _spots.Count(s => s.Kind == Kind.Stick); i++) m.Block(d, light, solid, dark, line, 0.503 + i * 0.05, 0.527 + i * 0.05, 0.14, 0.44, W - 0.13, W - 0.01);
        // Graphics card, lying flat across the case, with the edge of its cooler towards the glass.
        m.Block(d, light, solid, dark, line, 0.05, 0.64, 0.5, 0.575, 0.12, W - 0.01);
        d.DrawLine(line, m.At(0.07, 0.522, 0.12), m.At(0.62, 0.522, 0.12));
        // The shroud over the power supply, which the strip runs along.
        m.Block(d, dark, inside, dark, line, 0, L, 0.84, 1, 0.005, W);
        for (int i = 2; i >= 0; i--) { double y = 0.805 - i * 0.29; Frame(Part.Front, 0.855, y, 0.235, 0.143); }
        m.Face(d, solid, line, (0, 0, 0), (L, 0, 0), (L, 0, W), (0, 0, W)); // top of the case
        for (int i = 0; i < 9; i++) d.DrawLine(line, m.At(0.18 + i * 0.065, 0, 0.09), m.At(0.18 + i * 0.065, 0, W - 0.09));
    }

    /// <summary>What sits in front of the lights: the mesh over half the front, and the edges and shine of the glass.</summary>
    void Shell(DrawingContext d, Model m)
    {
        const double L = Model.Long, W = Model.Deep;
        var (nx, ny, nz) = Model.Nose;
        var (fx, fy, fz) = Model.NoseFar;
        SolidColorBrush See(Color c, double k) { var b = new SolidColorBrush(c) { Opacity = k }; b.Freeze(); return b; }
        // Mesh: mostly solid, but the fans behind it glow through.
        var weave = new DrawingBrush(new GeometryDrawing(See(Theme.Get("Case"), 0.55), null, new GeometryGroup { Children = { new EllipseGeometry(new(1.25, 1.25), 0.75, 0.75), new EllipseGeometry(new(3.75, 3.75), 0.75, 0.75) } })) { TileMode = TileMode.Tile, Viewport = new(0, 0, 5, 5), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, 5, 5), ViewboxUnits = BrushMappingMode.Absolute };
        weave.Freeze();
        (double, double, double)[] upper = [(L, 0, 0), (L, 0, W), (fx, fy, fz), (nx, ny, nz)], lower = [(L, 1, 0), (L, 1, W), (fx, fy, fz), (nx, ny, nz)];
        var edge = new Pen(Theme.Brush("CaseLine"), 1.5) { LineJoin = PenLineJoin.Round };
        foreach (var (face, k) in new[] { (upper, 0.5), (lower, 0.62) })
        {
            m.Face(d, See(Theme.Get("Fan"), k), null, face);
            m.Face(d, weave, edge, face);
        }
        // The frame along the slanted glass.
        var bar = new Pen(Shade("Fan", "Blade", 0.6), Math.Max(2.5, m.Size * 0.015)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        d.DrawGeometry(null, bar, Run([m.At(L, 0.005, 0.01), m.At(nx, ny, nz), m.At(L, 0.995, 0.01)]));
        // Shine across the side glass.
        m.Face(d, See(Colors.White, Theme.Dark ? 0.03 : 0.22), null, (0.1, 0, 0), (0.34, 0, 0), (0.12, 1, 0), (0, 1, 0), (0, 0.45, 0));
        m.Face(d, See(Colors.White, Theme.Dark ? 0.022 : 0.16), null, (0.42, 0, 0), (0.48, 0, 0), (0.26, 1, 0), (0.2, 1, 0));
        m.Face(d, null, edge, (0, 0, 0), (L, 0, 0), (L, 1, 0), (0, 1, 0));
        d.DrawLine(new Pen(Theme.Brush("Edge"), 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, m.At(L, 0, 0), m.At(L, 1, 0)); // the corner where the panes meet
    }

    static Point Mid(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    static Geometry Blade(Point c, double r, double turn)
    {
        var g = new StreamGeometry();
        Point P(double dist, double deg) { double a = (deg + turn) * Math.PI / 180; return new(c.X + Math.Cos(a) * dist * r, c.Y + Math.Sin(a) * dist * r); }
        using (var x = g.Open())
        {
            x.BeginFigure(P(0.5, 0), true, true);
            x.QuadraticBezierTo(P(0.78, 4), P(0.98, 26), true, false);
            x.ArcTo(P(0.98, 62), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
            x.QuadraticBezierTo(P(0.76, 48), P(0.5, 46), true, false);
        }
        g.Freeze();
        return g;
    }

    static Rect[] Real(IReadOnlyList<KeyCap> caps, Rect area)
    {
        double u = Math.Min(area.Width / KeyLayout.Width, area.Height / KeyLayout.Height), x = area.X + (area.Width - u * KeyLayout.Width) / 2, y = area.Y + (area.Height - u * KeyLayout.Height) / 2;
        return [.. caps.Select(k => new Rect(x + k.X * u, y + k.Y * u, k.W * u, k.H * u))];
    }

    /// <summary>Only the centre of each key is known, so each one reaches halfway to its neighbours.</summary>
    static Rect[] Caps(IReadOnlyList<(double X, double Y)> points, Rect area)
    {
        var rows = points.Select(p => p.Y).Distinct().OrderBy(y => y).ToList();
        double rowH = area.Height / rows.Count;
        // Positions run from the centre of the first key to the centre of the last, so leave half a key at each end.
        double half = 0.5 / Math.Max(1, points.GroupBy(p => p.Y).Max(g => g.Count()) - 1);
        var caps = new Rect[points.Count];
        foreach (var row in Enumerable.Range(0, points.Count).GroupBy(i => points[i].Y))
        {
            var r = row.OrderBy(i => points[i].X).ToList();
            double X(int n) => (points[r[n]].X + half) / (1 + 2 * half);
            double unit = r.Count > 1 ? Enumerable.Range(1, r.Count - 1).Min(n => X(n) - X(n - 1)) : 0.06;
            for (int n = 0; n < r.Count; n++)
            {
                double a = n == 0 ? 0 : (X(n) + X(n - 1)) / 2, b = n == r.Count - 1 ? 1 : (X(n) + X(n + 1)) / 2;
                if (n == 0) a = Math.Max(0, X(n) - Math.Max(unit, b - X(n)));
                if (n == r.Count - 1) b = Math.Min(1, X(n) + Math.Max(unit, X(n) - a));
                caps[r[n]] = new(area.X + a * area.Width + 1, area.Y + rows.IndexOf(points[r[n]].Y) * rowH + 1, Math.Max(2, (b - a) * area.Width - 2), rowH - 2);
            }
        }
        return caps;
    }

    void Marks()
    {
        using var d = _marks.RenderOpen();
        foreach (var s in _spots.Where(s => s.Kind == Kind.Keys && s.Zone!.Caps != null))
        {
            // These caps are solid, so the light only shows around them, as it does on the desk.
            double u = s.Keys[0].Width, edge = Math.Max(1.4, u * 0.12);
            Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
            // Straight up on screen, in the keyboard's own flat measure.
            var back = s.Turn;
            back.Invert();
            Vector up = back.Transform(new Vector(0, -u * 0.26));
            d.PushTransform(new MatrixTransform(s.Turn));
            foreach (int i in Enumerable.Range(0, s.Keys.Length).OrderBy(i => s.On(Mid(s.Keys[i])).Y))
            {
                var (low, high) = s.Zone!.Caps![i].Color switch { CapColor.Red => ("#A32C37", "#E0525A"), CapColor.Dark => ("#161A21", "#303845"), _ => ("#2C3540", "#5A6A7A") };
                var cap = Rect.Inflate(s.Keys[i], -edge, -edge);
                Brush side = B(low);
                for (int n = 0; n < 4; n++) d.DrawRoundedRectangle(side, null, Rect.Offset(Rect.Inflate(cap, -u * 0.02 * n, -u * 0.02 * n), up * (n / 4.0)), u * 0.14, u * 0.14);
                d.DrawRoundedRectangle(B(high), null, Rect.Offset(Rect.Inflate(cap, -u * 0.08, -u * 0.08), up), u * 0.14, u * 0.14);
            }
            // The knob, in the corner that has no key.
            var knob = new Point(s.Keys[0].X + 18.75 * u, s.Keys[0].Y + 0.5 * u);
            for (int n = 0; n <= 6; n++) d.DrawEllipse(n < 6 ? Theme.Brush("Case") : Theme.Brush("Blade"), n is 0 or 6 ? new Pen(Theme.Brush("Edge"), 0.8) : null, knob + up * (n / 3.0), u * 0.42, u * 0.42);
            d.Pop();
        }
        foreach (var s in _spots.Where(s => s.Kind == Kind.Keys && s.Zone!.Caps == null))
        {
            var corners = new GeometryGroup { FillRule = FillRule.EvenOdd };
            foreach (var k in s.Keys) { corners.Children.Add(new RectangleGeometry(k)); corners.Children.Add(new RectangleGeometry(k, 2.5, 2.5)); }
            corners.Freeze();
            d.PushTransform(new MatrixTransform(s.Turn));
            d.DrawGeometry(Theme.Brush("Fan"), null, corners);
            d.Pop();
        }
        // The gaps between the blades lie over the light, which is what makes a lit fan look like a fan.
        var shade = new SolidColorBrush(Theme.Get("Case")) { Opacity = Theme.Dark ? 0.34 : 0.3 };
        shade.Freeze();
        foreach (var s in _spots.Where(s => s.Kind == Kind.Fan))
        {
            d.PushTransform(new MatrixTransform(s.Turn));
            for (int b = 0; b < 7; b++) d.DrawGeometry(shade, null, Blade(new(), s.Box.Width / 2 * 0.95, b * 360 / 7.0));
            d.Pop();
        }
        if (_model != null) Shell(d, _model);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Outline(Spot s, Pen pen)
        {
            if (s.Kind == Kind.Strip) { d.DrawGeometry(null, pen, Run(s.Path).GetWidenedPathGeometry(new Pen(Brushes.Black, _thick + 9) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }).GetOutlinedPathGeometry()); return; }
            d.PushTransform(new MatrixTransform(s.Turn));
            if (s.Kind == Kind.Fan) d.DrawEllipse(null, pen, new(), s.Box.Width / 2 + 1, s.Box.Width / 2 + 1);
            else d.DrawRoundedRectangle(null, pen, Rect.Inflate(s.Box, 3, 3), s.Kind == Kind.Keys ? 12 : 4, s.Kind == Kind.Keys ? 12 : 4);
            d.Pop();
        }
        Pen chosen = new(Theme.Brush("Ink"), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, over = new(Theme.Brush("Edge"), 1.5);
        var picked = _spots.Where(s => s.Zone != null && s.Zone.Id == _selected && (s.Part == null || Matched(s))).ToList();
        var under = _hover == null ? [] : _spots.Where(s => s == _hover || s.Part != null && s.Part == _hover.Part).ToList();
        foreach (var s in under.Except(picked)) Outline(s, over);
        foreach (var s in picked) Outline(s, chosen);

        // One caption under the case, for whatever is pointed at or being set up.
        string Says(Spot s) => s.Part == null ? s.Name : !Matched(s) ? s.Zone == null ? $"{s.Name}: not on any port" : $"{s.Name}: click to match its port" : $"{s.Name}: {s.Zone!.Name.ToLowerInvariant()}";
        void Caption(string text, double middle, double y, bool strong)
        {
            var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Bahnschrift"), 13, Theme.Brush(strong ? "Ink" : "Muted"), dpi);
            d.DrawText(t, new(Math.Clamp(middle - t.Width / 2, 6, Math.Max(6, ActualWidth - t.Width - 6)), y));
        }
        if (_model != null)
        {
            var b = _model.Bounds;
            string text = under.FirstOrDefault(s => s.Kind != Kind.Keys) is { } u ? Says(u) : string.Join(", ", picked.Where(s => s.Kind != Kind.Keys).Select(Says).Distinct());
            Caption(Guiding ? "This fills in as you match each port" : text != "" ? text : _spots.Any(s => s.Part != null && s.Zone != null && !Matched(s)) ? "Click a fan to match its port" : "Your PC", b.X + b.Width * 0.5, b.Bottom + 8, text != "");
        }
        foreach (var s in _spots.Where(s => s.Kind == Kind.Keys)) Caption(s.Name, Mid(s.Seen).X, _model != null ? _model.Bounds.Bottom + 8 : s.Seen.Bottom + 14, picked.Contains(s) || under.Contains(s));
    }

    /// <summary>How a lit LED looks on screen: even a dim one keeps its colour, as it does to the eye.</summary>
    internal static (Color Seen, double Strength) See(Rgb c, Color unlit)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;
        if (max <= 0) return (unlit, 0);
        double k = Math.Pow(max, 0.6);
        byte M(byte from, byte v) => (byte)(from + (Math.Min(255, v / max) - from) * k);
        return (Color.FromRgb(M(unlit.R, c.R), M(unlit.G, c.G), M(unlit.B, c.B)), k);
    }

    (Brush Fill, Pen Line) Paint(Color c)
    {
        int key = c.R >> 2 << 12 | c.G >> 2 << 6 | c.B >> 2;
        if (_paint.TryGetValue(key, out var p)) return p;
        if (_paint.Count > 3000) _paint.Clear();
        var b = new SolidColorBrush(c);
        b.Freeze();
        var pen = new Pen(b, _thick);
        pen.Freeze();
        return _paint[key] = (b, pen);
    }

    readonly Dictionary<(int, double), Pen> _rings = [];
    Pen Ring(Color c, double thick)
    {
        var key = (c.R >> 2 << 12 | c.G >> 2 << 6 | c.B >> 2, thick);
        if (_rings.TryGetValue(key, out var pen)) return pen;
        if (_rings.Count > 3000) _rings.Clear();
        pen = new Pen(Paint(c).Fill, thick);
        pen.Freeze();
        return _rings[key] = pen;
    }

    void Spill(Point at, Color c, double strength, double size, int reach, double soft)
    {
        double gx = at.X / Cell - 0.5, gy = at.Y / Cell - 0.5;
        int x0 = Math.Max(0, (int)gx - reach), x1 = Math.Min(_gw - 1, (int)gx + reach + 1), y0 = Math.Max(0, (int)gy - reach), y1 = Math.Min(_gh - 1, (int)gy + reach + 1);
        // The spread is the same in both directions, so each is worked out once and multiplied.
        if (x1 < x0) return;
        Span<float> across = stackalloc float[x1 - x0 + 1];
        float wide = (float)(1 / (2 * soft * soft));
        for (int x = x0; x <= x1; x++) across[x - x0] = MathF.Exp(-(float)((x - gx) * (x - gx)) * wide);
        for (int y = y0; y <= y1; y++)
        {
            float down = (float)(strength * size) * MathF.Exp(-(float)((y - gy) * (y - gy)) * wide);
            for (int x = x0, i = (y * _gw + x0) * 4; x <= x1; x++, i += 4)
            {
                float a = down * across[x - x0];
                _light[i] += c.R * a; _light[i + 1] += c.G * a; _light[i + 2] += c.B * a; _light[i + 3] += a;
            }
        }
    }

    /// <summary>These fans are lit from the hub: a bright ring in the middle, and clear blades that carry its colour outward.</summary>
    void Fan(DrawingContext d, Spot s, Rgb[] leds, Color unlit, Action<Point, Color, double, double, int> glow)
    {
        var c = new Point();
        double r = s.Box.Width / 2, ring = r * 0.36;
        int each = s.Zone == null ? 8 : Math.Clamp(Setting!(s.Zone).FanLeds, 1, 60), first = s.First * each;
        Rgb Led(int i) => leds.Length == 0 ? Rgb.Black : leds[(first + i) % leds.Length];
        double R = 0, G = 0, B = 0;
        for (int i = 0; i < each; i++) { var l = Led(i); R += l.R; G += l.G; B += l.B; }
        var (body, power) = See(new((byte)(R / each), (byte)(G / each), (byte)(B / each)), unlit);
        if (power > 0)
        {
            Color Fade(double a) => Color.FromArgb((byte)(255 * a * power), body.R, body.G, body.B);
            d.DrawEllipse(new RadialGradientBrush(Fade(0.95), Fade(0.5)) { GradientOrigin = new(0.5, 0.5) }, null, c, r * 0.97, r * 0.97);
        }
        Point On(double t, double far) => new(c.X + Math.Sin(t * 2 * Math.PI) * far, c.Y - Math.Cos(t * 2 * Math.PI) * far);
        for (int i = 0; i < each; i++)
        {
            var (seen, k) = See(Led(i), unlit);
            var pen = Ring(seen, r * 0.13);
            int parts = Math.Max(1, (int)Math.Ceiling(24.0 / each));
            for (int n = 0; n < parts; n++) d.DrawLine(pen, On((i + (double)n / parts) / each, ring), On((i + (n + 1.08) / parts) / each, ring));
            glow(s.On(On((i + 0.5) / each, r * 0.62)), seen, k, 2 * Math.PI * r * 0.8 / each / Cell, i);
        }
        d.DrawEllipse(Theme.Brush("Fan"), null, c, r * 0.28, r * 0.28);
    }

    /// <summary>Draws one frame.</summary>
    public void Draw()
    {
        if (Engine == null || _glow == null) return;
        var unlit = Theme.Get("Unlit");
        Array.Clear(_light);
        double near = Theme.Dark ? 0.2 : 0.12, wall = Theme.Dark ? 0.012 : 0.014;
        using var d = _lit.RenderOpen();
        d.DrawImage(_glow, new(0, 0, _gw * Cell, _gh * Cell));
        foreach (var s in _spots)
        {
            var leds = s.Zone == null ? [] : Engine.Frame(s.Zone);
            void Glow(Point at, Color seen, double k, double size, int i)
            {
                if (k <= 0) return;
                size = Math.Min(size, 4); // a single LED lights its surroundings, not the whole case
                Spill(at, seen, k * near, size, 4, 1.7);
                if (i % 6 == 0) Spill(at, seen, k * wall, size * 6, 16, 7);
            }
            if (s.Kind == Kind.Fan)
            {
                d.PushTransform(new MatrixTransform(s.Turn));
                Fan(d, s, leds, unlit, Glow);
                d.Pop();
                continue;
            }
            int count = s.Kind == Kind.Strip && s.Zone != null ? Math.Min(leds.Length, Math.Max(2, Setting!(s.Zone).Leds)) : leds.Length;
            double total = s.Kind == Kind.Strip ? Enumerable.Range(1, s.Path.Length - 1).Sum(i => (s.Path[i] - s.Path[i - 1]).Length) : 0;
            if (count == 0 && s.Kind == Kind.Strip) (leds, count) = ([Rgb.Black], 1);
            d.PushTransform(new MatrixTransform(s.Turn));
            for (int i = 0; i < count; i++)
            {
                var (seen, k) = See(leds[i], unlit);
                var paint = Paint(seen);
                if (s.Kind == Kind.Strip)
                {
                    double from = total * i / count, to = total * (i + 1) / count, run = 0;
                    // Follow the corners: draw the piece of each side that this LED covers.
                    for (int n = 1; n < s.Path.Length; n++)
                    {
                        var side = s.Path[n] - s.Path[n - 1];
                        double a = Math.Max(from, run), b = Math.Min(to, run + side.Length);
                        if (b > a) d.DrawLine(paint.Line, s.Path[n - 1] + side * ((a - run) / side.Length), s.Path[n - 1] + side * ((b - run) / side.Length));
                        double mid = (from + to) / 2;
                        if (mid >= run && mid < run + side.Length) Glow(s.Path[n - 1] + side * ((mid - run) / side.Length), seen, k, total / count / Cell, i);
                        run += side.Length;
                    }
                }
                else if (s.Kind == Kind.Stick)
                {
                    double each = (s.Box.Height - 8) / count;
                    var bar = new Rect(s.Box.X + 1.5, s.Box.Y + 4 + i * each, Math.Max(0.5, s.Box.Width - 3), Math.Max(0.5, each - 1));
                    d.DrawRectangle(paint.Fill, null, bar);
                    Glow(s.On(Mid(bar)), seen, k, each / Cell, i);
                }
                else
                {
                    if (i >= s.Keys.Length) break;
                    d.DrawRectangle(paint.Fill, null, s.Keys[i]);
                    Glow(s.On(Mid(s.Keys[i])), seen, k, s.Keys[i].Width / Cell * 0.6, i);
                }
            }
            d.Pop();
        }
        for (int i = 0; i < _pixels.Length; i++)
        {
            float sum = _light[i * 4 + 3];
            if (sum <= 0.002f) { _pixels[i] = 0; continue; }
            // Fade out before the edge, so the glow is never cut off in a line.
            double a = (1 - Math.Exp(-sum)) * 0.75 * Math.Min(1, Math.Min(i / _gw, _gh - 1 - i / _gw) / 5.0);
            int whole = (int)Math.Min(255, a * 255 + _grain[i]);
            int P(int n) => (int)Math.Min(whole, _light[i * 4 + n] / sum * a + _grain[i]);
            _pixels[i] = whole << 24 | P(0) << 16 | P(1) << 8 | P(2);
        }
        _glow.WritePixels(new(0, 0, _gw, _gh), _pixels, _gw * 4, 0);
    }
}
