using System;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;

namespace ComicBlaze.Services;

public sealed class OpfsComicReader : IComicPageSource
{
    private readonly ComicOpfsStorage _storage;
    private bool _disposed;

    internal OpfsComicReader(ComicOpfsStorage storage, StoredComicInfo manifest)
    {
        _storage = storage;
        Manifest = manifest;
    }

    public StoredComicInfo Manifest { get; }

    public System.Collections.Generic.IReadOnlyList<ComicPageIndex> Index => Manifest.Pages;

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
        ObjectDisposedException.ThrowIf(_disposed, this);

        var index = FindIndex(page);
        if (index < 0)
        {
            return null;
        }

        var storedPageIndex = Manifest.PageFileIndexes is { Count: > 0 } pageFileIndexes
            ? pageFileIndexes[index]
            : index;
        var bytes = await _storage.GetPageAsync(Manifest.Id, storedPageIndex, cancellationToken);
        return new ComicReaderPage(index, page.Name, page.ContentType, bytes);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        return ValueTask.CompletedTask;
    }

    private int FindIndex(ComicPageIndex page)
    {
        for (var index = 0; index < Index.Count; index++)
        {
            if (Index[index] == page)
            {
                return index;
            }
        }

        return -1;
    }
}
