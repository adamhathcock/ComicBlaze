using System;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;

namespace ComicBlaze.Services;

internal sealed class ComicPageNavigator : IAsyncDisposable
{
    private readonly object _stateLock = new();
    private IComicPageSource? _reader;
    private CancellationTokenSource? _pageLoadCancellation;
    private long _pageRequestId;

    public IComicPageSource? Reader => _reader;

    public ComicReaderPage? CurrentPage { get; private set; }

    public ComicReaderPage? FacingPage { get; private set; }

    public Func<string, Task>? LoadingPage { get; set; }

    public Func<string, Task>? LoadedPage { get; set; }

    public Func<IComicPageSource, ComicReaderPage, Task>? PageDisplayed { get; set; }

    public async Task ReplaceReaderAsync(IComicPageSource? reader)
    {
        IComicPageSource? previousReader;
        CancellationTokenSource? cancellation;
        lock (_stateLock)
        {
            _pageRequestId++;
            cancellation = _pageLoadCancellation;
            _pageLoadCancellation = null;
            previousReader = _reader;
            _reader = reader;
            CurrentPage = null;
            FacingPage = null;
        }

        Cancel(cancellation);
        if (previousReader is not null)
        {
            await previousReader.DisposeAsync();
        }
    }

    public async Task LoadAsync(
        int pageIndex,
        bool twoPages,
        Func<ComicReaderPage, ComicReaderPage?, Func<bool>, Task<bool>> displayPages
    )
    {
        ArgumentNullException.ThrowIfNull(displayPages);

        IComicPageSource reader;
        ComicReaderPage? currentPage;
        ComicReaderPage? facingPage;
        string pageName;
        CancellationTokenSource cancellation;
        CancellationTokenSource? previousCancellation;
        long requestId;
        lock (_stateLock)
        {
            if (_reader is null || pageIndex < 0 || pageIndex >= _reader.Index.Count)
            {
                return;
            }

            reader = _reader;
            currentPage = CurrentPage;
            facingPage = FacingPage;
            pageName = reader.Index[pageIndex].Name;
            cancellation = new CancellationTokenSource();
            previousCancellation = _pageLoadCancellation;
            _pageLoadCancellation = cancellation;
            requestId = ++_pageRequestId;
        }

        Cancel(previousCancellation);
        try
        {
            if (LoadingPage is not null)
            {
                await LoadingPage(pageName);
            }

            ValueTask<ComicReaderPage?> GetPageAsync(int index)
            {
                if (currentPage?.Index == index)
                {
                    return ValueTask.FromResult<ComicReaderPage?>(currentPage);
                }

                return facingPage?.Index == index
                    ? ValueTask.FromResult<ComicReaderPage?>(facingPage)
                    : reader.GetPageByIndex(index, cancellation.Token);
            }

            var page = await GetPageAsync(pageIndex);
            if (page is null || !IsCurrentRequest(reader, requestId))
            {
                return;
            }

            var spread = ComicPageSpread.ForPage(pageIndex, reader.Index.Count, twoPages);
            var facing = spread.GetFacingIndex(pageIndex) is { } facingIndex
                ? await GetPageAsync(facingIndex)
                : null;
            if (
                !IsCurrentRequest(reader, requestId)
                || !await displayPages(page, facing, () => IsCurrentRequest(reader, requestId))
            )
            {
                return;
            }

            Task? displayed;
            lock (_stateLock)
            {
                if (!ReferenceEquals(reader, _reader) || requestId != _pageRequestId)
                {
                    return;
                }

                var moved = !ReferenceEquals(CurrentPage, page);
                CurrentPage = page;
                FacingPage = facing;
                displayed = moved ? PageDisplayed?.Invoke(reader, page) : null;
            }

            if (displayed is not null)
            {
                await displayed;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A newer page request superseded this one.
        }
        catch (Exception) when (!IsCurrentRequest(reader, requestId))
        {
            // A failure from a superseded request must not replace the current page's status.
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_pageLoadCancellation, cancellation))
                {
                    _pageLoadCancellation = null;
                }
            }

            if (IsCurrentRequest(reader, requestId) && LoadedPage is not null)
            {
                await LoadedPage(pageName);
            }

            cancellation.Dispose();
        }
    }

    private bool IsCurrentRequest(IComicPageSource reader, long requestId)
    {
        lock (_stateLock)
        {
            return ReferenceEquals(reader, _reader) && requestId == _pageRequestId;
        }
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The matching request completed between the replacement and cancellation.
        }
    }

    public ValueTask DisposeAsync()
    {
        return new ValueTask(ReplaceReaderAsync(null));
    }
}
