using System;

namespace ComicBlaze.Services;

internal enum ReaderAction
{
    None,
    Previous,
    Next,
    ToggleControls,
}

internal sealed class ReaderGesture(
    double x,
    double y,
    double timestamp,
    bool touch,
    bool canSwipe = true
)
{
    private const int TapTolerance = 8;
    private bool _moved;
    private bool _scrolling;

    public double X => x;
    public double Y => y;
    public bool IsTouchTap => touch && !_moved;

    public bool Near(ReaderGesture other) => double.Hypot(x - other.X, y - other.Y) <= 32;

    public void MarkMoved() => _moved = true;

    public void Move(double clientX, double clientY)
    {
        var dx = Math.Abs(clientX - x);
        var dy = Math.Abs(clientY - y);
        _scrolling |= dy > 12 && dy > dx;
        _moved |= double.Hypot(dx, dy) > TapTolerance;
    }

    public ReaderAction Finish(
        double clientX,
        double clientY,
        double endTime,
        double left,
        double width
    )
    {
        if (_scrolling)
        {
            return ReaderAction.None;
        }

        var dx = clientX - x;
        var dy = clientY - y;
        var elapsed = endTime - timestamp;
        if (_moved || double.Hypot(dx, dy) > TapTolerance)
        {
            _moved = true;
            return touch && canSwipe ? Swipe(dx, dy, elapsed) : ReaderAction.None;
        }

        if (elapsed >= 500)
        {
            return ReaderAction.None;
        }

        if (!touch)
        {
            return ReaderAction.ToggleControls;
        }

        return ((x - left) / width) switch
        {
            < 0.3 => ReaderAction.Previous,
            > 0.7 => ReaderAction.Next,
            _ => ReaderAction.ToggleControls,
        };
    }

    public static ReaderAction Swipe(double dx, double dy, double elapsed) =>
        elapsed < 800 && Math.Abs(dx) >= 45 && Math.Abs(dx) > 1.5 * Math.Abs(dy)
            ? dx < 0
                ? ReaderAction.Next
                : ReaderAction.Previous
            : ReaderAction.None;
}
