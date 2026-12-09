using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal static class ComicArchiveFileLoader
{
    public static async Task<WorkerComicReader> OpenAsync(IBrowserFile file, IJSRuntime javascript)
    {
        var bytes = await ReadArchiveAsync(file);
        var module = await javascript.ImportModuleAsync("./js/comic-opfs-client.js");
        var id = Guid.NewGuid().ToString("N");
        try
        {
            var index = await module.InvokeBrowserAsync<ComicPageIndex[]>(
                "openArchive",
                id,
                file.Name,
                bytes
            );
            return new WorkerComicReader(module, id, index);
        }
        catch
        {
            await module.DisposeAsync();
            throw;
        }
    }

    internal static async Task<byte[]> ReadArchiveAsync(
        IBrowserFile file,
        CancellationToken cancellationToken = default
    )
    {
        const int chunkSize = 64 * 1024;
        ArgumentNullException.ThrowIfNull(file);
        var bytes = new byte[checked((int)file.Size)];
        await using var uploadedArchive = file.OpenReadStream(file.Size, cancellationToken);
        var remaining = bytes.AsMemory();
        while (!remaining.IsEmpty)
        {
            var length = Math.Min(chunkSize, remaining.Length);
            await uploadedArchive.ReadExactlyAsync(remaining[..length], cancellationToken);
            remaining = remaining[length..];
        }

        return bytes;
    }
}

internal sealed class WorkerComicReader(
    IJSObjectReference module,
    string id,
    IReadOnlyList<ComicPageIndex> index
) : IComicPageSource
{
    private bool _disposed;

    public IReadOnlyList<ComicPageIndex> Index => index;

    public async ValueTask<ComicReaderPage?> GetPageByIndex(
        int pageIndex,
        CancellationToken cancellationToken = default
    )
    {
        if (pageIndex < 0 || pageIndex >= Index.Count)
        {
            return null;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        var page = Index[pageIndex];
        var bytes = await module.InvokeBrowserAsync<byte[]>(
            "getArchivePage",
            cancellationToken,
            id,
            pageIndex
        );
        return new ComicReaderPage(pageIndex, page.Name, page.ContentType, bytes);
    }

    public ValueTask<ComicReaderPage?> GetPage(
        ComicPageIndex page,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(page);
        ObjectDisposedException.ThrowIf(_disposed, this);
        for (var pageIndex = 0; pageIndex < Index.Count; pageIndex++)
        {
            if (StringComparer.Ordinal.Equals(Index[pageIndex].Name, page.Name))
            {
                return GetPageByIndex(pageIndex, cancellationToken);
            }
        }

        return ValueTask.FromResult<ComicReaderPage?>(null);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            await module.InvokeBrowserVoidAsync("closeArchive", id);
        }
        finally
        {
            await module.DisposeAsync();
        }
    }
}
