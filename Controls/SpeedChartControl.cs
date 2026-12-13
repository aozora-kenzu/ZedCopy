using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ZedCopy.Controls;

public enum SpeedChartTheme
{
    Blue,
    Teal,
    Green,
    Amber,
    Red,
    Muted
}

public enum SpeedChartMode
{
    Copy,
    Delete,
    Network
}

public sealed class SpeedChartControl : Control
{
    private sealed record ThemeResources(
        IBrush BackdropBrush,
        IBrush AreaGradient,
        IPen StrokePenNormal,
        IPen StrokePenCompact);

    // Cache statis untuk menghindari alokasi ulang Brush/Pen/Typeface pada setiap frame Render()
    private static readonly IBrush BgBrush = new SolidColorBrush(Color.Parse("#14161b"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(15, 255, 255, 255)), 1);
    private static readonly IPen LiveLinePen = new Pen(new SolidColorBrush(Color.FromArgb(230, 240, 244, 248)), 1.2);
    private static readonly IBrush TextShadowBrush = new SolidColorBrush(Color.FromArgb(200, 15, 17, 22));
    private static readonly IBrush TextMainBrush = new SolidColorBrush(Color.Parse("#e6edf3"));
    private static readonly Typeface LabelTypeface = new(new FontFamily("Segoe UI, Inter, sans-serif"));

    private static readonly Dictionary<SpeedChartTheme, ThemeResources> PaletteCache = new()
    {
        [SpeedChartTheme.Blue] = CreateThemeResources(
            Color.FromArgb(41, 97, 175, 239),
            Color.FromArgb(217, 94, 200, 248),
            Color.FromArgb(107, 94, 200, 248),
            Color.Parse("#7fd6ff")),
        [SpeedChartTheme.Teal] = CreateThemeResources(
            Color.FromArgb(41, 86, 182, 194),
            Color.FromArgb(214, 86, 182, 194),
            Color.FromArgb(102, 86, 182, 194),
            Color.Parse("#7fd4df")),
        [SpeedChartTheme.Green] = CreateThemeResources(
            Color.FromArgb(41, 152, 195, 121),
            Color.FromArgb(209, 152, 195, 121),
            Color.FromArgb(97, 152, 195, 121),
            Color.Parse("#b5dc98")),
        [SpeedChartTheme.Amber] = CreateThemeResources(
            Color.FromArgb(41, 229, 192, 123),
            Color.FromArgb(209, 229, 192, 123),
            Color.FromArgb(97, 229, 192, 123),
            Color.Parse("#f0d295")),
        [SpeedChartTheme.Red] = CreateThemeResources(
            Color.FromArgb(46, 224, 108, 117),
            Color.FromArgb(214, 224, 108, 117),
            Color.FromArgb(107, 224, 108, 117),
            Color.Parse("#f28b94")),
        [SpeedChartTheme.Muted] = CreateThemeResources(
            Color.FromArgb(36, 132, 139, 152),
            Color.FromArgb(140, 132, 139, 152),
            Color.FromArgb(61, 132, 139, 152),
            Color.Parse("#a0a8b7"))
    };

    private static ThemeResources CreateThemeResources(Color backdrop, Color fillTop, Color fillBot, Color stroke)
    {
        var strokeBrush = new SolidColorBrush(stroke);
        var grad = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(fillTop, 0),
                new GradientStop(fillBot, 1)
            }
        };
        return new ThemeResources(
            new SolidColorBrush(backdrop),
            grad,
            new Pen(strokeBrush, 1.6),
            new Pen(strokeBrush, 1.3));
    }

    private readonly List<(double Pct, double Speed)> _points = new();
    private double _chartPct;
    private double _currentSpeed;
    private double _avgSpeed;
    private double _peakSpeed;
    private SpeedChartMode _mode = SpeedChartMode.Copy;
    private SpeedChartTheme _theme = SpeedChartTheme.Blue;

    public bool Compact { get; set; }

    public double CurrentSpeed => _currentSpeed;
    public double AverageSpeed => _avgSpeed;
    public double PeakSpeed => _peakSpeed;
    public SpeedChartMode Mode => _mode;
    public int PointCount => _points.Count;

    public void Reset(SpeedChartMode mode)
    {
        _mode = mode;
        _points.Clear();
        _chartPct = 0;
        _currentSpeed = 0;
        _avgSpeed = 0;
        _peakSpeed = 0;
        _theme = mode switch
        {
            SpeedChartMode.Delete => SpeedChartTheme.Red,
            SpeedChartMode.Network => SpeedChartTheme.Teal,
            _ => SpeedChartTheme.Blue
        };
        InvalidateVisual();
    }

    public void SetTheme(SpeedChartTheme theme, double? forcePct = null)
    {
        _theme = theme;
        if (forcePct.HasValue)
            _chartPct = Math.Clamp(forcePct.Value, 0, 100);
        InvalidateVisual();
    }

    public void RecordSample(double pct, double instantSpeed, double avgSpeed)
    {
        _chartPct = Math.Clamp(pct, 0, 100);
        _currentSpeed = Math.Max(0, instantSpeed);
        _avgSpeed = Math.Max(0, avgSpeed);
        if (_currentSpeed > _peakSpeed)
            _peakSpeed = _currentSpeed;

        if (_points.Count == 0)
        {
            if (_chartPct > 0 || _currentSpeed > 0)
            {
                _points.Add((0, _currentSpeed));
                if (_chartPct > 0.05)
                    _points.Add((_chartPct, _currentSpeed));
            }
        }
        else
        {
            var prev = _points[^1];
            if (_chartPct > prev.Pct + 0.05 || (_chartPct >= 100 && prev.Pct < 100))
                _points.Add((_chartPct, _currentSpeed));
        }

        InvalidateVisual();
    }

    public string FormatSpeed(double val) => _mode switch
    {
        SpeedChartMode.Delete => $"{(val >= 10 ? Math.Round(val).ToString("N0", CultureInfo.InvariantCulture) : val.ToString("0.0", CultureInfo.InvariantCulture))} items/s",
        SpeedChartMode.Network => $"{val.ToString("0.0", CultureInfo.InvariantCulture)} Mbps",
        _ => $"{val.ToString("0.0", CultureInfo.InvariantCulture)} MB/s"
    };

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0)
            return;

        // Background
        context.FillRectangle(BgBrush, new Rect(0, 0, w, h));

        // Subtle Windows-style grid
        const int cols = 10;
        for (int i = 1; i < cols; i++)
        {
            var x = Math.Round((w / cols) * i) + 0.5;
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, h));
        }

        var rows = Compact ? 3 : 4;
        for (int i = 1; i < rows; i++)
        {
            var y = Math.Round((h / rows) * i) + 0.5;
            context.DrawLine(GridPen, new Point(0, y), new Point(w, y));
        }

        var themeRes = PaletteCache[_theme];
        var progressX = (Math.Clamp(_chartPct, 0, 100) / 100.0) * w;
        var yMax = Math.Max(Math.Max(_peakSpeed, _currentSpeed), 1.0) * 1.35;

        double padTop = Compact ? 4 : 6;
        double padBot = 2;
        double usableH = Math.Max(4, h - padTop - padBot);
        double SpeedToY(double val) => padTop + usableH - (Math.Max(0, val) / yMax) * usableH;

        if (progressX > 0.5)
        {
            context.FillRectangle(themeRes.BackdropBrush, new Rect(0, 0, progressX, h));
        }

        if (_points.Count > 0 && progressX > 0.5)
        {
            var pts = new List<Point>(_points.Count + 1);
            foreach (var pt in _points)
            {
                pts.Add(new Point((Math.Clamp(pt.Pct, 0, 100) / 100.0) * w, SpeedToY(pt.Speed)));
            }
            if (progressX > pts[^1].X + 0.5)
            {
                pts.Add(new Point(progressX, SpeedToY(_currentSpeed)));
            }

            var fillGeom = new StreamGeometry();
            using (var gctx = fillGeom.Open())
            {
                gctx.BeginFigure(new Point(0, h), isFilled: true);
                gctx.LineTo(pts[0]);
                for (int i = 1; i < pts.Count; i++)
                    gctx.LineTo(pts[i]);
                gctx.LineTo(new Point(pts[^1].X, h));
                gctx.EndFigure(isClosed: true);
            }

            context.DrawGeometry(themeRes.AreaGradient, null, fillGeom);

            var strokeGeom = new StreamGeometry();
            using (var sctx = strokeGeom.Open())
            {
                sctx.BeginFigure(pts[0], isFilled: false);
                for (int i = 1; i < pts.Count; i++)
                    sctx.LineTo(pts[i]);
                sctx.EndFigure(isClosed: false);
            }
            context.DrawGeometry(null, Compact ? themeRes.StrokePenCompact : themeRes.StrokePenNormal, strokeGeom);
        }

        // Full-width live-speed horizontal line
        var lineY = Math.Round(Math.Clamp(SpeedToY(_currentSpeed), padTop, h - padBot)) + 0.5;
        context.DrawLine(LiveLinePen, new Point(0, lineY), new Point(w, lineY));

        // Label
        var label = $"Speed: {FormatSpeed(_currentSpeed)}";
        var fontSize = Compact ? 10.5 : 11.0;
        var textShadow = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, fontSize, TextShadowBrush);
        var textMain = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, fontSize, TextMainBrush);

        bool showBelow = lineY < (Compact ? 18 : 20);
        double textY = showBelow ? lineY + 3 : lineY - textMain.Height - 3;
        double textX = Math.Max(4, w - textMain.Width - 8);

        context.DrawText(textShadow, new Point(textX + 1, textY + 1));
        context.DrawText(textMain, new Point(textX, textY));
    }
}
