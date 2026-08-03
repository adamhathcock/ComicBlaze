using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace ComicBlaze.Components;

public sealed class ComicReader : IComicPageSource, IDisposable
{
    public const long DefaultPageCacheByteLimit = 64L * 1024 * 1024;

    private readonly Stream _archiveStream;
    private readonly IArchive _archive;
    private readonly ComicArchiveIndex _index;
    private readonly ComicPageCache _pageCache;
    private readonly SemaphoreSlim _pageLoadLock = new(1, 1);
    private readonly object _synchronousPageLoadLock = new();
    private bool _disposed;

    public Func<string, Task>? LoadingPage { get; set; }
    public Func<string, Task>? LoadedPage { get; set; }

    public IReadOnlyList<ComicPageIndex> Index => _index.Pages;

    public ComicReader(Stream stream, long pageCacheByteLimit = DefaultPageCacheByteLimit)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCacheByteLimit);

        _archiveStream = stream;
        _archive = ArchiveFactory.OpenArchive(stream, new ReaderOptions
        {
            LeaveStreamOpen = true,
            ArchiveEncoding = new ArchiveEncoding
            {
                Default = Encoding.UTF8,
                Password = Encoding.UTF8,
            },
        });
        _index = new ComicArchiveIndex(_archive);
        _pageCache = new ComicPageCache(pageCacheByteLimit);
    }

    public async ValueTask<ComicReaderPage?> GetPageByIndex(int index, CancellationToken cancellationToken = default)
    {
        if (index < 0 || index >= Index.Count)
        {
            return null;
        }

        return await GetPage(Index[index], cancellationToken);
    }

    public ComicReaderPage? GetPageByIndexSynchronously(int index)
    {
        if (index < 0 || index >= Index.Count)
        {
            return null;
        }

        ThrowIfDisposed();
        lock (_synchronousPageLoadLock)
        {
            ThrowIfDisposed();
            var page = Index[index];
            if (!_index.TryGet(page.Name, out var archiveEntry, out var indexedPage, out var position))
            {
                return null;
            }

            if (_pageCache.TryGet(indexedPage.Name, out var cachedBytes))
            {
                return new ComicReaderPage(position, indexedPage.Name, indexedPage.ContentType, cachedBytes);
            }

            using var pageStream = archiveEntry.OpenEntryStream();
            using var memoryStream = new MemoryStream();
            pageStream.CopyTo(memoryStream);
            var bytes = memoryStream.ToArray();
            _pageCache.Add(indexedPage.Name, bytes);
            return new ComicReaderPage(position, indexedPage.Name, indexedPage.ContentType, bytes);
        }
    }

    public async ValueTask<ComicReaderPage?> GetPageByInfo(string name, CancellationToken cancellationToken = default)
    {
        var page = Index.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
        return page is null ? null : await GetPage(page, cancellationToken);
    }

    public async ValueTask<ComicReaderPage?> GetPage(ComicPageIndex page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        ThrowIfDisposed();

        await _pageLoadLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            if (!_index.TryGet(page.Name, out var archiveEntry, out var indexedPage, out var position))
            {
                return null;
            }

            if (_pageCache.TryGet(indexedPage.Name, out var cachedBytes))
            {
                return new ComicReaderPage(position, indexedPage.Name, indexedPage.ContentType, cachedBytes);
            }

            return await ExtractPageAsync(archiveEntry, indexedPage, position, cancellationToken);
        }
        finally
        {
            _pageLoadLock.Release();
        }
    }

    private async ValueTask<ComicReaderPage> ExtractPageAsync(
        IArchiveEntry archiveEntry,
        ComicPageIndex page,
        int position,
        CancellationToken cancellationToken)
    {
        var startedLoading = false;
        try
        {
            startedLoading = true;
            if (LoadingPage is not null)
            {
                await LoadingPage.Invoke(page.Name);
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var pageStream = archiveEntry.OpenEntryStream();
            using var memoryStream = new MemoryStream();
            await CopyToAsync(pageStream, memoryStream, 82 * 1024, cancellationToken);

            var bytes = memoryStream.ToArray();
            _pageCache.Add(page.Name, bytes);
            return new ComicReaderPage(position, page.Name, page.ContentType, bytes);
        }
        finally
        {
            if (startedLoading && LoadedPage is not null)
            {
                await LoadedPage.Invoke(page.Name);
            }
        }
    }

    private static async ValueTask CopyToAsync(
        Stream source,
        Stream destination,
        int bufferSize,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            while (true)
            {
                var bytesRead = await source.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken);
                if (bytesRead == 0)
                {
                    return;
                }

                await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                await Task.Yield();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        await _pageLoadLock.WaitAsync();
        try
        {
            DisposeCore();
        }
        finally
        {
            _pageLoadLock.Release();
        }
    }

    public void Dispose()
    {
        DisposeCore();
    }

    private void DisposeCore()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pageCache.Clear();
        _archive.Dispose();
        _archiveStream.Dispose();
    }
}
