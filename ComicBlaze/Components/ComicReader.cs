using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace ComicBlaze.Components;

public sealed class ComicReader : IComicPageSource
{
    public const long DefaultPageCacheByteLimit = 64L * 1024 * 1024;

    private readonly IAsyncArchive _archive;
    private readonly ComicArchiveIndex _index;
    private readonly ComicPageCache _pageCache;
    private readonly SemaphoreSlim _archiveLock = new(1, 1);
    private bool _disposed;

    private ComicReader(IAsyncArchive archive, ComicArchiveIndex index, long pageCacheByteLimit)
    {
        _archive = archive;
        _index = index;
        _pageCache = new ComicPageCache(pageCacheByteLimit);
    }

    public IReadOnlyList<ComicPageIndex> Index => _index.Pages;

    public static Task<ComicReader> OpenAsync(
        Stream stream,
        string? fileName = null,
        long pageCacheByteLimit = DefaultPageCacheByteLimit,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(pageCacheByteLimit);

        return OpenCoreAsync(stream, fileName, pageCacheByteLimit, cancellationToken);
    }

    public async ValueTask<ComicReaderPage?> GetPageByIndex(
        int index,
        CancellationToken cancellationToken = default
    )
    {
        if (index < 0 || index >= Index.Count)
        {
            return null;
        }

        return await GetPage(Index[index], cancellationToken);
    }

    public async ValueTask<ComicReaderPage?> GetPage(
        ComicPageIndex page,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(page);

        await _archiveLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            if (!_index.TryGet(page.Name, out var entry, out var indexedPage, out var position))
            {
                return null;
            }

            if (_pageCache.TryGet(indexedPage.Name, out var cachedBytes))
            {
                return new ComicReaderPage(
                    position,
                    indexedPage.Name,
                    indexedPage.ContentType,
                    cachedBytes
                );
            }

            var extractedPage = await ExtractPageAsync(
                entry,
                indexedPage,
                position,
                cancellationToken
            );
            _pageCache.Add(indexedPage.Name, extractedPage.Bytes);
            return extractedPage;
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _archiveLock.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pageCache.Clear();
            await _archive.DisposeAsync();
        }
        finally
        {
            _archiveLock.Release();
        }
    }

    private static async Task<ComicReader> OpenCoreAsync(
        Stream stream,
        string? fileName,
        long pageCacheByteLimit,
        CancellationToken cancellationToken
    )
    {
        IAsyncArchive? archive = null;
        try
        {
            archive = await ArchiveFactory.OpenAsyncArchive(
                stream,
                ComicArchiveOptions.CreateReaderOptions(fileName),
                cancellationToken
            );
            var index = await ComicArchiveIndex.CreateAsync(archive, cancellationToken);
            return new ComicReader(archive, index, pageCacheByteLimit);
        }
        catch
        {
            if (archive is not null)
            {
                await archive.DisposeAsync();
            }
            else
            {
                stream.Dispose();
            }

            throw;
        }
    }

    private static async Task<ComicReaderPage> ExtractPageAsync(
        IArchiveEntry entry,
        ComicPageIndex page,
        int position,
        CancellationToken cancellationToken
    )
    {
        await using var pageStream = new MemoryStream();
        await entry.WriteToAsync(
            pageStream,
            new ExtractionOptions { CheckCrc = true },
            cancellationToken: cancellationToken
        );
        return new ComicReaderPage(position, page.Name, page.ContentType, pageStream.ToArray());
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
