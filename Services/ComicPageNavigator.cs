using System;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;

namespace ComicBlaze.Services;

internal sealed class ComicPageNavigator : IAsyncDisposable
{
    private IComicPageSource? _reader;
    private CancellationTokenSource? _pageLoadCancellation;
    private long _pageRequestId;

    public IComicPageSource? Reader => _reader;

    public ComicReaderPage? CurrentPage { get; private set; }

    public Task LoadAsync(int pageIndex, Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage)
    {
        var reader = _reader;
        return reader is null
            ? Task.CompletedTask
            : LoadAsync(cancellationToken => reader.GetPageByIndex(pageIndex, cancellationToken), displayPage);
    }

    public Task LoadAsync(ComicPageIndex page, Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage)
    {
        ArgumentNullException.ThrowIfNull(page);

        var reader = _reader;
        return reader is null
            ? Task.CompletedTask
            : LoadAsync(cancellationToken => reader.GetPage(page, cancellationToken), displayPage);
    }

    public async Task ReplaceReaderAsync(IComicPageSource? reader)
    {
        Interlocked.Increment(ref _pageRequestId);
        var cancellation = Interlocked.Exchange(ref _pageLoadCancellation, null);
        Cancel(cancellation);

        var previousReader = _reader;
        _reader = reader;
        CurrentPage = null;
        if (previousReader is not null)
        {
            await previousReader.DisposeAsync();
        }
    }

    private async Task LoadAsync(
        Func<CancellationToken, ValueTask<ComicReaderPage?>> getPage,
        Func<ComicReaderPage, Func<bool>, Task<bool>> displayPage)
    {
        ArgumentNullException.ThrowIfNull(displayPage);

        var cancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(ref _pageLoadCancellation, cancellation);
        Cancel(previousCancellation);
        var requestId = Interlocked.Increment(ref _pageRequestId);

        try
        {
            var page = await getPage(cancellation.Token);
            if (page is null || !IsCurrentRequest(requestId))
            {
                return;
            }

            if (await displayPage(page, () => IsCurrentRequest(requestId)) && IsCurrentRequest(requestId))
            {
                CurrentPage = page;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A newer page request superseded this one.
        }
        catch (ObjectDisposedException) when (!IsCurrentRequest(requestId))
        {
            // The active archive was replaced while this request was pending.
        }
        finally
        {
            Interlocked.CompareExchange(ref _pageLoadCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    private bool IsCurrentRequest(long requestId)
    {
        return requestId == Interlocked.Read(ref _pageRequestId);
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The matching request completed between the exchange and cancellation.
        }
    }

    public ValueTask DisposeAsync()
    {
        return new ValueTask(ReplaceReaderAsync(null));
    }
}
