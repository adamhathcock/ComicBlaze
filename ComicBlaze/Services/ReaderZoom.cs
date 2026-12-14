using System;

namespace ComicBlaze.Services;

// The browser scrolls the spread so the point under the old midpoint follows the fingers.
public readonly record struct ZoomChange(
    double Scale,
    double Ratio,
    double FromX,
    double FromY,
    double ToX,
    double ToY
);

internal sealed class ReaderZoom
{
    private readonly record struct Pair(double X, double Y, double Span)
    {
        public static Pair Measure(double x1, double y1, double x2, double y2) =>
            new((x1 + x2) / 2, (y1 + y2) / 2, Math.Max(1, double.Hypot(x2 - x1, y2 - y1)));
    }

    private Pair _start;
    private Pair _last;
    private double _startTime;
    private bool _tracking;
    private bool _pinching;

    public double Scale { get; private set; } = 1;

    public ZoomChange DoubleTap(double x, double y)
    {
        var point = new Pair(x, y, 0);
        return ZoomAt(Scale > 1 ? 1 : 2.5, point, point);
    }

    public void Start(double x1, double y1, double x2, double y2, double timestamp)
    {
        _start = _last = Pair.Measure(x1, y1, x2, y2);
        _startTime = timestamp;
        _tracking = true;
        _pinching = false;
    }

    public ZoomChange? Move(double x1, double y1, double x2, double y2)
    {
        if (!_tracking)
        {
            return null;
        }

        var anchor = _pinching ? _last : _start;
        _last = Pair.Measure(x1, y1, x2, y2);
        // Allow a little drift during parallel swipes. Once pinching, never turn the page.
        _pinching |= Math.Abs(_last.Span - _start.Span) > Math.Max(8, _start.Span * 0.08);
        return _pinching ? ZoomAt(Scale * _last.Span / anchor.Span, anchor, _last) : null;
    }

    public ReaderAction Finish(double timestamp)
    {
        if (!_tracking)
        {
            return ReaderAction.None;
        }

        _tracking = false;
        return _pinching
            ? ReaderAction.None
            : ReaderGesture.Swipe(_last.X - _start.X, _last.Y - _start.Y, timestamp - _startTime);
    }

    public void Reset(bool keepZoom)
    {
        _tracking = false;
        if (!keepZoom)
        {
            Scale = 1;
        }
    }

    private ZoomChange ZoomAt(double scale, Pair from, Pair to)
    {
        var previous = Scale;
        Scale = Math.Clamp(scale, 1, 5);
        return new ZoomChange(Scale, Scale / previous, from.X, from.Y, to.X, to.Y);
    }
}
