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
        var stale = navigator.LoadAsync(0, async (_, isCurrent) =>
        {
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

        await navigator.LoadAsync(1, (_, _) => Task.FromResult(true));
        finishStalePage.SetResult();
        await stale;

        Assert.False(staleWasCurrent);
        Assert.Equal(1, navigator.CurrentPage?.Index);
        Assert.Equal((current, 1), Assert.Single(committed));
    }

    [Fact]
    public async Task APageThatCannotBeDisplayedDoesNotCommit()
    {
        await using var navigator = new ComicPageNavigator();
        await navigator.ReplaceReaderAsync(new PageSource());
        navigator.PageDisplayed = (_, _) =>
            throw new Xunit.Sdk.XunitException("Page was not displayed.");

        await navigator.LoadAsync(0, (_, _) => Task.FromResult(false));

        Assert.Null(navigator.CurrentPage);
    }

    private sealed class PageSource : IComicPageSource
    {
        public IReadOnlyList<ComicPageIndex> Index { get; } =
        [new("first.png", "image/png"), new("second.png", "image/png")];

        public ValueTask<ComicReaderPage?> GetPageByIndex(
            int index,
            CancellationToken cancellationToken = default
        )
        {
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
