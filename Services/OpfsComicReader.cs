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

    public Func<string, Task>? LoadingPage { get; set; }

    public Func<string, Task>? LoadedPage { get; set; }

    public System.Collections.Generic.IReadOnlyList<ComicPageIndex> Index => Manifest.Pages;

    public async ValueTask<ComicReaderPage?> GetPageByIndex(int index, CancellationToken cancellationToken = default)
    {
        if (index < 0 || index >= Index.Count)
        {
            return null;
        }

        return await GetPage(Index[index], cancellationToken);
    }

    public async ValueTask<ComicReaderPage?> GetPage(ComicPageIndex page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var index = FindIndex(page);
        if (index < 0)
        {
            return null;
        }

        try
        {
            if (LoadingPage is not null)
            {
                await LoadingPage(page.Name);
            }

            var bytes = await _storage.GetPageAsync(Manifest.Id, index, cancellationToken);
            return new ComicReaderPage(index, page.Name, page.ContentType, bytes);
        }
        finally
        {
            if (LoadedPage is not null)
            {
                await LoadedPage(page.Name);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _storage.CloseAsync(Manifest.Id);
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
