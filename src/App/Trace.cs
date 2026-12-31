using System.Windows;
using System.Windows.Media;

namespace Afterglow;

/// <summary>A thin line of the last two minutes, in the app's own ink.</summary>
sealed class Trace : FrameworkElement
{
    const double Span = 120;
    readonly List<(double At, double Value)> _points = [];
    readonly double _least;

    /// <param name="least">The smallest range the height stands for, so a tiny wobble doesn't look like a jump.</param>
    public Trace(double least) { _least = least; Height = 26; }

    public void Add(double at, double value)
    {
        _points.Add((at, value));
        _points.RemoveAll(p => p.At < at - Span - 2);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        dc.DrawRectangle(Theme.Brush("Line"), null, new Rect(0, h - 1, w, 1));
        if (_points.Count == 0) return;
        double now = _points[^1].At, low = _points.Min(p => p.Value), high = _points.Max(p => p.Value);
        double room = Math.Max(high - low, _least), floor = (low + high - room) / 2;
        Point Place((double At, double Value) p) => new(w - 4 - (now - p.At) / Span * (w - 4), h - 6 - (p.Value - floor) / room * (h - 10));
        var line = new StreamGeometry();
        using (var g = line.Open())
            for (int i = 0; i < _points.Count; i++)
            {
                // Nothing was read while the page was closed, so leave a gap there.
                if (i == 0 || _points[i].At - _points[i - 1].At > 6) g.BeginFigure(Place(_points[i]), false, false);
                else g.LineTo(Place(_points[i]), true, true);
            }
        line.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawGeometry(null, new Pen(Theme.Brush("Edge"), 1.5) { LineJoin = PenLineJoin.Round }, line);
        dc.DrawEllipse(Theme.Brush("Ink"), null, Place(_points[^1]), 3, 3);
        dc.Pop();
    }
}
