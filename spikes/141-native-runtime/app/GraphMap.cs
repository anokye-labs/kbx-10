using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Kbx10Spike;

/// <summary>
/// A native map: XAML shapes and text, no browser. The best connected items get an icon, a name where it fits, and typed
/// lines. The rest are dots around the edge, because 500 names cannot be read on one screen.
/// </summary>
public sealed class GraphMap : Canvas
{
    private const int Full = 40; // the web version also draws 40
    private const double LabelSize = 24;
    private sealed class Spot
    {
        public readonly Rectangle Body = new(); public readonly Path Icon = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
        public readonly TextBlock Text = new() { FontSize = LabelSize, MaxWidth = 250, TextTrimming = TextTrimming.CharacterEllipsis };
        public readonly Border Label;  // a dim backing keeps the name readable where lines pass behind it
        public Spot() => Label = new() { Child = Text, Background = new SolidColorBrush(Look.Ground) { Opacity = 0.72 }, CornerRadius = new(4), Padding = new(4, 0, 4, 2), IsHitTestVisible = false };
        public Item Item = null!; public string? IconName; public double X, Y, Width, Height; public Rect? Words;
    }
    private readonly List<Spot> _spots = [];
    private readonly List<Ellipse> _dots = [];
    private readonly List<Point> _dotAt = [];
    private readonly Canvas _dotLayer = new() { IsHitTestVisible = false };
    private (int Count, double Width, double Height) _dotRoom; private double _dotBand;
    private readonly Dictionary<string, Point> _places = [];
    private readonly Dictionary<string, Path> _lines = [];
    private readonly Path _chosenLines = new() { Stroke = Look.Brush(Look.Gold), StrokeThickness = 4, IsHitTestVisible = false };
    private readonly Ellipse _chosenDot = new() { Width = 26, Height = 26, Fill = Look.Brush(Look.Gold), IsHitTestVisible = false };
    private readonly Border _callout = new() { Background = Look.Brush("#0B0F14"), BorderBrush = Look.Brush(Look.Gold), BorderThickness = new(2), CornerRadius = new(6), Padding = new(12, 4, 12, 6), IsHitTestVisible = false,
        Child = new TextBlock { FontSize = LabelSize, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis } };
    private IReadOnlyList<Item> _nodes = [];
    private IReadOnlyList<Relation> _relations = [];
    private string _center = ""; private string? _chosen; private int _used, _dotsUsed;

    public event Action<string>? Picked;
    public TextBlock? Legend { get; set; }
    public int Marks => _used + _dotsUsed;
    public bool Shows(string id) => _places.ContainsKey(id);
    public int Names => _spots.Take(_used).Count(s => s.Words is not null);
    public int Icons => _spots.Take(_used).Count(s => s.Icon.Data is not null);
    public int LinesDrawn { get; private set; }
    public int LineStyles => _lines.Values.Count(p => p.Visibility == Visibility.Visible);

    public GraphMap()
    {
        SetZIndex(_chosenLines, 1); SetZIndex(_chosenDot, 4); SetZIndex(_callout, 5);
        Children.Add(_dotLayer); Children.Add(_chosenLines); Children.Add(_chosenDot); Children.Add(_callout);
        SizeChanged += (_, _) => Draw();
    }

    public void Show(string center, Around around) { (_center, _nodes, _relations, _chosen) = (center, around.Items, around.Relations, null); Draw(); }

    public void Choose(string? id)
    {
        var old = _chosen; _chosen = id;
        foreach (var spot in _spots.Take(_used)) if (spot.Item.Id == old || spot.Item.Id == id) Paint(spot);
        var lines = new GeometryGroup();
        var at = default(Point);
        var known = id is not null && _places.TryGetValue(id, out at);
        if (known) foreach (var r in _relations) if (r.From == id || r.To == id) if (_places.TryGetValue(r.From, out var a) && _places.TryGetValue(r.To, out var b)) lines.Children.Add(Bend(a, b));
        _chosenLines.Data = lines;
        foreach (var path in _lines.Values) path.Opacity = lines.Children.Count > 0 ? 0.32 : 0.7; // let the chosen item's own lines stand out
        var spotted = _spots.Take(_used).FirstOrDefault(s => s.Item.Id == id);
        _chosenDot.Visibility = known && spotted is null ? Visibility.Visible : Visibility.Collapsed;
        SetLeft(_chosenDot, at.X - 13); SetTop(_chosenDot, at.Y - 13);
        // The chosen item is always named, even where its name did not fit.
        _callout.Visibility = known && spotted?.Words is null ? Visibility.Visible : Visibility.Collapsed;
        if (_callout.Visibility == Visibility.Collapsed) return;
        ((TextBlock)_callout.Child).Text = _nodes.First(n => n.Id == id).Title;
        _callout.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        var size = _callout.DesiredSize; var below = at.Y + (spotted?.Height / 2 ?? 13) + 6;
        SetLeft(_callout, Math.Clamp(at.X - size.Width / 2, 0, Math.Max(0, ActualWidth - size.Width)));
        SetTop(_callout, below + size.Height > ActualHeight ? at.Y - (spotted?.Height / 2 ?? 13) - 6 - size.Height : below);
    }

    private void Draw()
    {
        if (ActualWidth < 100 || ActualHeight < 100 || _nodes.Count == 0) return;
        var full = _nodes.OrderByDescending(n => n.Id == _center).ThenByDescending(n => n.Links).ThenBy(n => n.Id, StringComparer.Ordinal).Take(Full).ToList();
        var rest = _nodes.Except(full).ToList();
        while (_spots.Count < full.Count) Add();
        _places.Clear(); _used = full.Count;
        for (var i = 0; i < _spots.Count; i++)
        {
            var spot = _spots[i];
            spot.Body.Visibility = spot.Icon.Visibility = i < _used ? Visibility.Visible : Visibility.Collapsed;
            spot.Label.Visibility = Visibility.Collapsed; spot.Words = null;
            if (i >= _used) continue;
            spot.Item = full[i];
            // Shapes shrink as the map fills, so there is room for names.
            var crowd = Math.Clamp((full.Count - 12) / 28.0, 0, 1);
            var size = (i == 0 ? 92 : 46) - 10 * crowd + Math.Min(52 - 24 * crowd, (9 - 4 * crowd) * Math.Sqrt(full[i].Links));
            var wide = full[i].Icon?.StartsWith("Document", StringComparison.Ordinal) == true;
            (spot.Width, spot.Height) = (wide ? size * 1.2 : size, size);
            if (spot.IconName != full[i].Icon) { spot.IconName = full[i].Icon; spot.Icon.Data = Look.Icon(spot.IconName); }
        }
        var band = PlaceDots(rest);
        Arrange(band);
        foreach (var spot in _spots.Take(_used)) _places[spot.Item.Id] = new(spot.X, spot.Y);
        DrawLines();
        NameWhatFits();
        foreach (var spot in _spots.Take(_used)) Paint(spot);
        Explain(rest.Count);
        Choose(_chosen);
    }

    private void Add()
    {
        var spot = new Spot();
        SetZIndex(spot.Body, 2); SetZIndex(spot.Icon, 3); SetZIndex(spot.Label, 3);
        spot.Body.Tapped += (_, _) => Picked?.Invoke(spot.Item.Id);
        Children.Add(spot.Body); Children.Add(spot.Icon); Children.Add(spot.Label); _spots.Add(spot);
    }

    /// <summary>Rings of dots just inside the edge. Returns how much room they take.</summary>
    private double PlaceDots(List<Item> rest)
    {
        // Hidden with opacity, and moved only when their number or the space changes: moving 460 shapes on every step cost frames.
        _dotLayer.Opacity = rest.Count == 0 ? 0 : 0.75; _dotsUsed = rest.Count;
        if (rest.Count == 0) return 0;
        if (_dotRoom != (rest.Count, ActualWidth, ActualHeight)) RingDots(rest.Count);
        for (var i = 0; i < rest.Count; i++)
        {
            var tint = Look.Tint(rest[i].Cluster); if (!ReferenceEquals(_dots[i].Fill, tint)) _dots[i].Fill = tint;
            _places[rest[i].Id] = _dotAt[i];
        }
        return _dotBand;
    }

    private void RingDots(int count)
    {
        while (_dots.Count < count) { var dot = new Ellipse { Width = 10, Height = 10, IsHitTestVisible = false }; _dots.Add(dot); _dotLayer.Children.Add(dot); }
        for (var i = 0; i < _dots.Count; i++) _dots[i].Opacity = i < count ? 1 : 0;
        // On a small map the rings move closer together, so they never take more than a quarter from each side.
        var gap = Math.Min(20, Math.Min(ActualWidth, ActualHeight) * 0.25 / Rings(count));
        _dotAt.Clear(); var ring = 0;
        while (_dotAt.Count < count)
        {
            double a = ActualWidth / 2 - 10 - ring * gap, b = ActualHeight / 2 - 10 - ring * gap;
            var here = Math.Min(Math.Max(24, (int)(Math.PI * (a + b) / 20)), count - _dotAt.Count);
            for (var i = 0; i < here; i++)
            {
                var angle = 2 * Math.PI * (i + ring * 0.5) / here; var at = new Point(ActualWidth / 2 + Math.Cos(angle) * a, ActualHeight / 2 + Math.Sin(angle) * b);
                SetLeft(_dots[_dotAt.Count], at.X - 5); SetTop(_dots[_dotAt.Count], at.Y - 5); _dotAt.Add(at);
            }
            ring++;
        }
        _dotBand = ring * gap; _dotRoom = (count, ActualWidth, ActualHeight);
    }

    /// <summary>How many rings the dots need at the usual spacing.</summary>
    private int Rings(int count)
    {
        var rings = 0;
        for (; count > 0; rings++) count -= Math.Max(24, (int)(Math.PI * (ActualWidth / 2 + ActualHeight / 2 - 20 - rings * 40) / 20));
        return Math.Max(1, rings);
    }

    /// <summary>A small force layout. No randomness, so a topic looks the same each time someone returns to it.</summary>
    private void Arrange(double band)
    {
        var n = _used; double w = ActualWidth - 2 * band, h = ActualHeight - 2 * band; var squash = w / h;
        double[] x = new double[n], y = new double[n], fx = new double[n], fy = new double[n];
        for (var i = 1; i < n; i++) { var r = Math.Sqrt((double)i / n) * h * 0.45; x[i] = Math.Cos(i * 2.399963) * r * squash; y[i] = Math.Sin(i * 2.399963) * r; }
        var at = _spots.Take(n).Select((s, i) => (s.Item.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var pulls = _relations.Where(r => r.From != r.To && at.ContainsKey(r.From) && at.ContainsKey(r.To)).Select(r => (A: Math.Min(at[r.From], at[r.To]), B: Math.Max(at[r.From], at[r.To]))).Distinct().ToList();
        var ideal = Math.Sqrt(w * h / n) * 0.9;
        const int Steps = 260;
        for (var step = 0; step < Steps; step++)
        {
            Array.Clear(fx); Array.Clear(fy);
            for (var i = 0; i < n; i++) for (var j = i + 1; j < n; j++)
            {
                double dx = (x[i] - x[j]) / squash, dy = y[i] - y[j], d = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), push = ideal * ideal / d / d;
                fx[i] += dx * push; fy[i] += dy * push; fx[j] -= dx * push; fy[j] -= dy * push;
            }
            foreach (var (a, b) in pulls)
            {
                double dx = (x[a] - x[b]) / squash, dy = y[a] - y[b], d = Math.Sqrt(dx * dx + dy * dy), pull = d / ideal * (a == 0 ? 0.35 : 0.8);
                fx[a] -= dx * pull; fy[a] -= dy * pull; fx[b] += dx * pull; fy[b] += dy * pull;
            }
            var reach = ideal * 0.5 * (1 - (double)step / Steps);
            for (var i = 1; i < n; i++) // the topic itself stays in the middle
            {
                fx[i] -= x[i] / squash * 0.15; fy[i] -= y[i] * 0.15;
                var f = Math.Max(1e-6, Math.Sqrt(fx[i] * fx[i] + fy[i] * fy[i])); var move = Math.Min(f, reach) / f;
                x[i] += fx[i] * move * squash; y[i] += fy[i] * move;
            }
        }
        // Fill the space, then push apart what still touches, leaving room for a name under each shape.
        double sx = 1, sy = 1;
        if (n > 1) { sx = Math.Max(10, w / 2 - 80) / Math.Max(1, x.Max(Math.Abs)); sy = Math.Max(10, h / 2 - 80) / Math.Max(1, y.Max(Math.Abs)); }
        for (var i = 0; i < n; i++) { x[i] *= sx; y[i] *= sy; }
        for (var pass = 0; pass < 200; pass++) for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                double ox = (_spots[i].Width + _spots[j].Width) / 2 + 56 - Math.Abs(x[i] - x[j]), oy = (_spots[i].Height + _spots[j].Height) / 2 + 42 - Math.Abs(y[i] - y[j]);
                if (ox <= 0 || oy <= 0) continue;
                var share = i == 0 ? 0 : 0.5;
                if (ox < oy) { var s = x[i] < x[j] ? -ox : ox; x[i] += s * share; x[j] -= s * (1 - share); } else { var s = y[i] < y[j] ? -oy : oy; y[i] += s * share; y[j] -= s * (1 - share); }
            }
            if (i == 0) continue;
            double mx = Math.Max(0, w / 2 - _spots[i].Width / 2 - 8), my = Math.Max(0, h / 2 - _spots[i].Height / 2 - 40);
            x[i] = Math.Clamp(x[i], -mx, mx); y[i] = Math.Clamp(y[i], -my, my);
        }
        for (var i = 0; i < n; i++) { _spots[i].X = ActualWidth / 2 + x[i]; _spots[i].Y = ActualHeight / 2 + y[i]; }
    }

    private void DrawLines()
    {
        foreach (var path in _lines.Values) path.Visibility = Visibility.Collapsed;
        LinesDrawn = 0;
        foreach (var kind in _relations.Where(r => r.From != r.To).DistinctBy(r => (r.From, r.To, r.Kind)).GroupBy(r => r.Kind))
        {
            var group = new GeometryGroup();
            foreach (var r in kind)
            {
                // Only between shapes. Lines to 460 dots would hide everything else; choosing a dot shows its own.
                if (!IsSpot(r.From, out var a) || !IsSpot(r.To, out var b)) continue;
                group.Children.Add(Bend(a, b)); LinesDrawn++;
            }
            if (group.Children.Count == 0) continue;
            if (!_lines.TryGetValue(kind.Key, out var path))
            {
                var look = Look.For(kind.Key);
                path = _lines[kind.Key] = new() { Stroke = Look.Brush(look.Color), StrokeThickness = look.Width, IsHitTestVisible = false };
                if (look.Dash is { } dash) { path.StrokeDashArray = []; foreach (var d in dash) path.StrokeDashArray.Add(d); }
                Children.Add(path);
            }
            path.Data = group; path.Visibility = Visibility.Visible;
        }
    }
    private bool IsSpot(string id, out Point at) { at = default; return _spots.Take(_used).Any(s => s.Item.Id == id) && _places.TryGetValue(id, out at); }
    private static PathGeometry Bend(Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y; var middle = new Point((a.X + b.X) / 2 - dy * 0.08, (a.Y + b.Y) / 2 + dx * 0.08);
        var figure = new PathFigure { StartPoint = a, IsClosed = false, IsFilled = false }; figure.Segments.Add(new QuadraticBezierSegment { Point1 = middle, Point2 = b });
        var made = new PathGeometry(); made.Figures.Add(figure); return made;
    }

    private void NameWhatFits()
    {
        var bodies = _spots.Take(_used).Select(s => new Rect(s.X - s.Width / 2 - 4, s.Y - s.Height / 2 - 4, s.Width + 8, s.Height + 8)).ToList(); var taken = new List<Rect>();
        for (var i = 0; i < _used; i++) // best connected first
        {
            var spot = _spots[i]; spot.Text.Text = spot.Item.Title; spot.Label.Visibility = Visibility.Visible;
            spot.Label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            double lw = spot.Label.DesiredSize.Width, lh = spot.Label.DesiredSize.Height, hw = spot.Width / 2 + 8, hh = spot.Height / 2 + 4;
            Point[] options = [new(spot.X - lw / 2, spot.Y + hh), new(spot.X - lw / 2, spot.Y - hh - lh), new(spot.X + hw, spot.Y - lh / 2), new(spot.X - hw - lw, spot.Y - lh / 2),
                new(spot.X - lw * 0.25, spot.Y + hh), new(spot.X - lw * 0.75, spot.Y + hh), new(spot.X - lw * 0.25, spot.Y - hh - lh), new(spot.X - lw * 0.75, spot.Y - hh - lh)];
            foreach (var o in options)
            {
                var words = new Rect(o.X, o.Y, lw, lh);
                if (words.Left < 0 || words.Top < 0 || words.Right > ActualWidth || words.Bottom > ActualHeight) continue;
                if (taken.Any(t => Touch(t, words)) || bodies.Where((_, k) => k != i).Any(t => Touch(t, words))) continue;
                spot.Words = words; taken.Add(words); SetLeft(spot.Label, o.X); SetTop(spot.Label, o.Y); break;
            }
            if (spot.Words is null) spot.Label.Visibility = Visibility.Collapsed;
        }
    }
    private static bool Touch(Rect a, Rect b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private void Paint(Spot spot)
    {
        bool chosen = spot.Item.Id == _chosen, center = spot.Item.Id == _center; var color = center ? Look.Gold : Look.ClusterColor(spot.Item.Cluster);
        var body = spot.Body; body.Width = spot.Width; body.Height = spot.Height;
        body.RadiusX = body.RadiusY = spot.IconName?.StartsWith("Document", StringComparison.Ordinal) == true || spot.IconName?.StartsWith("Folder", StringComparison.Ordinal) == true ? spot.Height * 0.22 : spot.Height / 2;
        body.Fill = Look.Brush(Look.Mix(color, chosen || center ? 0.5 : 0.25)); body.Stroke = Look.Brush(chosen ? Look.Gold : color); body.StrokeThickness = chosen ? 6 : 2.5;
        SetLeft(body, spot.X - spot.Width / 2); SetTop(body, spot.Y - spot.Height / 2);
        var size = spot.Height * 0.52; spot.Icon.Width = spot.Icon.Height = size; spot.Icon.Fill = Look.Brush("#F2F5F8"); SetLeft(spot.Icon, spot.X - size / 2); SetTop(spot.Icon, spot.Y - size / 2);
        spot.Text.Foreground = Look.Brush(chosen ? Look.Gold : Microsoft.UI.Colors.White);
    }

    private void Explain(int dots)
    {
        if (Legend is null) return;
        Legend.Inlines.Clear();
        void Say(string text, Brush brush) => Legend.Inlines.Add(new Run { Text = text, Foreground = brush });
        var words = Look.Brush("#C3CCD6");
        foreach (var c in _nodes.GroupBy(n => n.Cluster).OrderByDescending(g => g.Count()).Take(8)) { Say("\u25CF\u00A0", Look.Tint(c.Key)); Say(Look.ClusterName(c.Key).Replace(' ', '\u00A0') + "    ", words); }
        foreach (var (kind, path) in _lines) if (path.Visibility == Visibility.Visible) { var look = Look.For(kind); Say((look.Dash is null ? "\u2501\u2501" : "\u2505\u2505") + "\u00A0", Look.Brush(look.Color)); Say(look.Label.Replace(' ', '\u00A0') + "    ", words); }
        if (dots > 0) Say($"{_used}\u00A0of\u00A0{_nodes.Count} items drawn in full, the rest as dots", words);
    }
}
