using ComicBlaze.Services;
using Xunit;

namespace ComicBlaze.Tests;

public sealed class ReaderGestureTests
{
    [Fact]
    public void TouchTapsUseReaderBoundsButMouseClicksAlwaysToggleControls()
    {
        static ReaderAction Tap(double x, bool touch = true) =>
            new ReaderGesture(x, 100, 0, touch).Finish(x, 100, 100, left: 200, width: 800);

        Assert.Equal(ReaderAction.Previous, Tap(400));
        Assert.Equal(ReaderAction.ToggleControls, Tap(600));
        Assert.Equal(ReaderAction.Next, Tap(900));
        Assert.Equal(ReaderAction.ToggleControls, Tap(900, touch: false));
    }

    [Fact]
    public void HorizontalSwipesOverrideTheStartingTapZone()
    {
        var left = new ReaderGesture(100, 100, 0, touch: true);
        left.Move(70, 105);
        Assert.Equal(ReaderAction.Next, left.Finish(30, 110, 600, 0, 800));

        var right = new ReaderGesture(700, 100, 0, touch: true);
        Assert.Equal(ReaderAction.Previous, right.Finish(780, 100, 100, 0, 800));
    }

    [Fact]
    public void PannablePagesStillAcceptTapsButRequireTwoFingersToSwipe()
    {
        var pan = new ReaderGesture(400, 100, 0, touch: true, canSwipe: false);
        Assert.Equal(ReaderAction.None, pan.Finish(100, 100, 200, 0, 800));
        var tap = new ReaderGesture(400, 100, 0, touch: true, canSwipe: false);
        Assert.Equal(ReaderAction.Next, tap.Finish(400, 100, 200, 100, 400));

        var zoom = new ReaderZoom();
        zoom.DoubleTap(400, 100);
        zoom.Start(300, 100, 500, 100, 0);
        Assert.Null(zoom.Move(200, 100, 410, 100));
        Assert.Equal(ReaderAction.Next, zoom.Finish(300));
        Assert.Equal(2.5, zoom.Scale);
    }

    [Fact]
    public void PinchingTracksTheMovingMidpointAndCannotBecomeASwipe()
    {
        var zoom = new ReaderZoom();
        zoom.Start(100, 100, 200, 100, 0);
        Assert.Equal(new ZoomChange(2, 2, 150, 100, 200, 110), zoom.Move(100, 110, 300, 110));
        Assert.Equal(new ZoomChange(2, 1, 200, 110, 300, 110), zoom.Move(200, 110, 400, 110));
        Assert.Equal(ReaderAction.None, zoom.Finish(400));
    }

    [Fact]
    public void PageResetHonorsZoomPreferenceAndEndsThePreviousGesture()
    {
        var zoom = new ReaderZoom();
        zoom.Start(100, 100, 200, 100, 0);
        zoom.Move(0, 100, 700, 100);
        zoom.Reset(keepZoom: true);
        Assert.Equal(5, zoom.Scale);
        Assert.Null(zoom.Move(50, 100, 150, 100));
        Assert.Equal(1, zoom.DoubleTap(200, 100).Scale);
        Assert.Equal(2.5, zoom.DoubleTap(200, 100).Scale);
        zoom.Reset(keepZoom: false);
        Assert.Equal(1, zoom.Scale);
    }

    [Fact]
    public void ScrollingOrDraggingBackToTheStartDoesNotTriggerATapOrSwipe()
    {
        var scroll = new ReaderGesture(100, 100, 0, touch: true);
        scroll.Move(105, 130);
        Assert.Equal(ReaderAction.None, scroll.Finish(200, 110, 150, 0, 800));

        var drag = new ReaderGesture(100, 100, 0, touch: true);
        drag.Move(125, 100);
        Assert.Equal(ReaderAction.None, drag.Finish(100, 100, 150, 0, 800));
    }

    [Theory]
    [InlineData(100, 100, 500)]
    [InlineData(160, 100, 800)]
    [InlineData(160, 150, 200)]
    public void LongPressesSlowSwipesAndDiagonalDragsAreIgnored(int x, int y, int duration)
    {
        var gesture = new ReaderGesture(100, 100, 0, touch: true);
        Assert.Equal(ReaderAction.None, gesture.Finish(x, y, duration, 0, 800));
    }
}
