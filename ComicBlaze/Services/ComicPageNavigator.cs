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

    public Func<string, Task>? LoadingPage { get; set; }

    public Func<string, Task>? LoadedPage { get; set; }

    public Func<IComicPageSource, ComicReaderPage, Task>? PageDisplayed { get; set; }

    public Task LoadAsync(int pageIndex, Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage)
    {
        IComicPageSource? reader;
        ComicPageIndex page;
        lock (_stateLock)
        {
            reader = _reader;
            if (reader is null || pageIndex < 0 || pageIndex >= reader.Index.Count)
            {
                return Task.CompletedTask;
            }

            page = reader.Index[pageIndex];
        }

        return LoadAsync(
            reader,
            page.Name,
            cancellationToken => reader.GetPageByIndex(pageIndex, cancellationToken),
            displayPage
        );
    }

    public Task LoadAsync(
        ComicPageIndex page,
        Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage
    )
    {
        ArgumentNullException.ThrowIfNull(page);

        IComicPageSource? reader;
        lock (_stateLock)
        {
            reader = _reader;
        }

        return reader is null
            ? Task.CompletedTask
            : LoadAsync(
                reader,
                page.Name,
                cancellationToken => reader.GetPage(page, cancellationToken),
                displayPage
            );
    }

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
        }

        Cancel(cancellation);
        if (previousReader is not null)
        {
            await previousReader.DisposeAsync();
        }
    }

    private async Task LoadAsync(
        IComicPageSource reader,
        string pageName,
        Func<CancellationToken, ValueTask<ComicReaderPage?>> getPage,
        Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage
    )
    {
        ArgumentNullException.ThrowIfNull(displayPage);

        CancellationTokenSource cancellation;
        CancellationTokenSource? previousCancellation;
        long requestId;
        lock (_stateLock)
        {
            if (!ReferenceEquals(reader, _reader))
            {
                return;
            }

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

            var page = await getPage(cancellation.Token);
            if (page is null || !IsCurrentRequest(reader, requestId))
            {
                return;
            }

            if (!await displayPage(page, () => IsCurrentRequest(reader, requestId)))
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

                CurrentPage = page;
                displayed = PageDisplayed?.Invoke(reader, page);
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
