using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using ComicBlaze.Services;
using Xunit;

namespace ComicBlaze.Tests;

public sealed class ComicPageNavigatorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupersededRequestsCannotCommitTheirPage(bool replaceReader)
    {
        await using var navigator = new ComicPageNavigator();
        var committed = new List<(IComicPageSource Reader, int Index)>();
        navigator.PageDisplayed = (reader, page) =>
        {
            committed.Add((reader, page.Index));
            return Task.CompletedTask;
        };

        var first = new PageSource();
        await navigator.ReplaceReaderAsync(first);
        var pageWaiting = new TaskCompletionSource();
        var finishStalePage = new TaskCompletionSource();
        bool? staleWasCurrent = null;
        int? staleFacingIndex = null;
        var stale = navigator.LoadAsync(1, true, async (_, facing, isCurrent) =>
        {
            staleFacingIndex = facing?.Index;
            pageWaiting.SetResult();
            await finishStalePage.Task;
            staleWasCurrent = isCurrent();
            return true;
        });
        await pageWaiting.Task;

        var current = first;
        if (replaceReader)
        {
            current = new PageSource();
            await navigator.ReplaceReaderAsync(current);
        }

        await navigator.LoadAsync(0, false, (_, _, _) => Task.FromResult(true));
        finishStalePage.SetResult();
        await stale;

        Assert.Equal(2, staleFacingIndex);
        Assert.False(staleWasCurrent);
        Assert.Equal(0, navigator.CurrentPage?.Index);
        Assert.Null(navigator.FacingPage);
        Assert.Equal((current, 0), Assert.Single(committed));
    }

    [Fact]
    public async Task APageThatCannotBeDisplayedDoesNotCommit()
    {
        await using var navigator = new ComicPageNavigator();
        await navigator.ReplaceReaderAsync(new PageSource());
        navigator.PageDisplayed = (_, _) =>
            throw new Xunit.Sdk.XunitException("Page was not displayed.");

        await navigator.LoadAsync(0, false, (_, _, _) => Task.FromResult(false));

        Assert.Null(navigator.CurrentPage);
    }

    [Fact]
    public async Task SwitchingLayoutsKeepsTheSelectedPageAndOnlyLoadsTheMissingPage()
    {
        await using var navigator = new ComicPageNavigator();
        var reader = new PageSource();
        await navigator.ReplaceReaderAsync(reader);
        var bookmarks = new List<int>();
        navigator.PageDisplayed = (_, page) =>
        {
            bookmarks.Add(page.Index);
            return Task.CompletedTask;
        };

        await navigator.LoadAsync(2, false, (_, _, _) => Task.FromResult(true));
        var selectedPage = navigator.CurrentPage;

        await navigator.LoadAsync(2, true, (_, _, _) => Task.FromResult(true));
        Assert.Same(selectedPage, navigator.CurrentPage);
        Assert.Equal(1, navigator.FacingPage?.Index);

        await navigator.LoadAsync(2, false, (_, _, _) => Task.FromResult(true));
        Assert.Same(selectedPage, navigator.CurrentPage);
        Assert.Null(navigator.FacingPage);
        Assert.Equal(new[] { 2, 1 }, reader.Requests);
        Assert.Equal(2, Assert.Single(bookmarks));
    }

    [Theory]
    [InlineData(0, 0, 0, -1, 1)]
    [InlineData(1, 1, 2, 0, 3)]
    [InlineData(11, 11, 12, 9, 13)]
    [InlineData(12, 11, 12, 9, 13)]
    [InlineData(23, 23, 23, 21, 24)]
    public void TwoPageNavigationKeepsTheCoverAndUnpairedEndSeparate(
        int selected,
        int first,
        int last,
        int previous,
        int next
    )
    {
        var spread = ComicPageSpread.ForPage(selected, 24, twoPages: true);
        Assert.Equal((first, last), (spread.FirstIndex, spread.LastIndex));
        Assert.Equal(previous, spread.PreviousIndex(twoPages: true));
        Assert.Equal(next, spread.NextIndex);
    }

    private sealed class PageSource : IComicPageSource
    {
        public List<int> Requests { get; } = [];

        public IReadOnlyList<ComicPageIndex> Index { get; } =
        [
            new("first.png", "image/png"),
            new("second.png", "image/png"),
            new("third.png", "image/png"),
        ];

        public ValueTask<ComicReaderPage?> GetPageByIndex(
            int index,
            CancellationToken cancellationToken = default
        )
        {
            Requests.Add(index);
            var page = Index[index];
            return ValueTask.FromResult<ComicReaderPage?>(
                new(index, page.Name, page.ContentType, [])
            );
        }

        public ValueTask<ComicReaderPage?> GetPage(
            ComicPageIndex page,
            CancellationToken cancellationToken = default
        ) => GetPageByIndex(page == Index[0] ? 0 : 1, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
