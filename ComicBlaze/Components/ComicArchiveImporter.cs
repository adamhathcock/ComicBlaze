using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace ComicBlaze.Components;

internal sealed class ComicArchiveImporter : IAsyncDisposable
{
    private readonly IAsyncArchive? _archive;
    private readonly IAsyncReader? _reader;
    private readonly List<ArchivePage>? _archivePages;
    private readonly Dictionary<string, ComicPageIndex> _pagesByName;
    private readonly List<ComicPageIndex> _discoveredPages;
    private readonly Dictionary<string, int> _storedPageIndexes = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _embeddedFields;
    private int _nextArchivePage;
    private bool _finished;
    private bool _disposed;

    private ComicArchiveImporter(
        IAsyncArchive? archive,
        IAsyncReader? reader,
        List<ArchivePage>? archivePages,
        Dictionary<string, ComicPageIndex> pagesByName,
        List<ComicPageIndex> discoveredPages
    )
    {
        _archive = archive;
        _reader = reader;
        _archivePages = archivePages;
        _pagesByName = pagesByName;
        _discoveredPages = discoveredPages;
    }

    public int TotalPages => _archivePages?.Count ?? 0;

    public static Task<ComicArchiveImporter> OpenAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return OpenCoreAsync(stream, fileName, cancellationToken);
    }

    public Task<ImportedComicPage?> GetNextPageAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return GetNextPageCoreAsync(cancellationToken);
    }

    public ComicArchiveImportResult Complete()
    {
        ThrowIfDisposed();
        if (!_finished)
        {
            throw new InvalidOperationException("Archive extraction has not completed.");
        }

        var pages = _archivePages is null
            ? SortPages(_discoveredPages)
            : SortPages(_pagesByName.Values);
        var pageFileIndexes = new int[pages.Length];
        for (var index = 0; index < pages.Length; index++)
        {
            pageFileIndexes[index] = _storedPageIndexes[pages[index].Name];
        }

        return new ComicArchiveImportResult(pages, pageFileIndexes, _embeddedFields);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeCoreAsync();
    }

    private static async Task<ComicArchiveImporter> OpenCoreAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken
    )
    {
        IAsyncArchive? archive = null;
        IAsyncReader? reader = null;
        try
        {
            var options = ComicArchiveOptions.CreateReaderOptions(fileName);
            var information = await ArchiveFactory.GetArchiveInformationAsync(
                stream,
                options,
                cancellationToken
            );
            stream.Position = 0;
            if (information?.SupportsRandomAccess == true)
            {
                archive = await ArchiveFactory.OpenAsyncArchive(stream, options, cancellationToken);
                var archivePages = new List<ArchivePage>();
                IArchiveEntry? comicInfo = null;
                var pagesByName = new Dictionary<string, ComicPageIndex>(StringComparer.Ordinal);
                await foreach (
                    var entry in archive.EntriesAsync.WithCancellation(cancellationToken)
                )
                {
                    if (
                        ComicArchiveIndex.TryCreatePage(entry, out var page)
                        && pagesByName.TryAdd(page.Name, page)
                    )
                    {
                        archivePages.Add(new ArchivePage(page, entry));
                    }
                    else if (comicInfo is null && ComicMetadataReader.IsComicInfo(entry))
                    {
                        comicInfo = entry;
                    }
                }

                if (await archive.IsSolidAsync() || archive.Type == ArchiveType.SevenZip)
                {
                    reader = await archive.ExtractAllEntriesAsync();
                    return new ComicArchiveImporter(archive, reader, archivePages, pagesByName, []);
                }

                var importer = new ComicArchiveImporter(
                    archive,
                    null,
                    archivePages,
                    pagesByName,
                    []
                );
                if (comicInfo is not null)
                {
                    await using var xml = await comicInfo.OpenEntryStreamAsync(cancellationToken);
                    importer._embeddedFields = await ComicMetadataReader.ReadAsync(
                        xml,
                        cancellationToken
                    );
                }
                return importer;
            }

            reader = await ReaderFactory.OpenAsyncReader(stream, options, cancellationToken);
            return new ComicArchiveImporter(
                null,
                reader,
                null,
                new Dictionary<string, ComicPageIndex>(StringComparer.Ordinal),
                []
            );
        }
        catch
        {
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }

            if (archive is not null)
            {
                await archive.DisposeAsync();
            }
            else if (reader is null)
            {
                stream.Dispose();
            }

            throw;
        }
    }

    private async Task<ImportedComicPage?> GetNextPageCoreAsync(CancellationToken cancellationToken)
    {
        if (_finished)
        {
            return null;
        }

        if (_reader is null)
        {
            if (_archivePages is null || _nextArchivePage >= _archivePages.Count)
            {
                _finished = true;
                return null;
            }

            var archivePage = _archivePages[_nextArchivePage++];
            return await ExtractArchivePageAsync(archivePage, cancellationToken);
        }

        while (await _reader.MoveToNextEntryAsync(cancellationToken))
        {
            if (!ComicArchiveIndex.TryCreatePage(_reader.Entry, out var discoveredPage))
            {
                if (_embeddedFields is null && ComicMetadataReader.IsComicInfo(_reader.Entry))
                {
                    await using var xml = await _reader.OpenEntryStreamAsync(cancellationToken);
                    _embeddedFields = await ComicMetadataReader.ReadAsync(xml, cancellationToken);
                }
                continue;
            }

            if (_archivePages is not null)
            {
                if (
                    !_pagesByName.TryGetValue(discoveredPage.Name, out discoveredPage)
                    || _storedPageIndexes.ContainsKey(discoveredPage.Name)
                )
                {
                    continue;
                }
            }
            else if (!_pagesByName.TryAdd(discoveredPage.Name, discoveredPage))
            {
                continue;
            }
            else
            {
                _discoveredPages.Add(discoveredPage);
            }

            return await ExtractReaderPageAsync(discoveredPage, cancellationToken);
        }

        _finished = true;
        return null;
    }

    private async Task<ImportedComicPage> ExtractArchivePageAsync(
        ArchivePage archivePage,
        CancellationToken cancellationToken
    )
    {
        using var destination = new MemoryStream();
        await archivePage.Entry.WriteToAsync(
            destination,
            new ExtractionOptions { CheckCrc = true },
            cancellationToken: cancellationToken
        );
        return CreateImportedPage(archivePage.Page, destination.ToArray());
    }

    private async Task<ImportedComicPage> ExtractReaderPageAsync(
        ComicPageIndex page,
        CancellationToken cancellationToken
    )
    {
        using var destination = new MemoryStream();
        await _reader!.WriteEntryToAsync(destination, cancellationToken);
        return CreateImportedPage(page, destination.ToArray());
    }

    private ImportedComicPage CreateImportedPage(ComicPageIndex page, byte[] bytes)
    {
        var storedPageIndex = _storedPageIndexes.Count;
        _storedPageIndexes.Add(page.Name, storedPageIndex);
        return new ImportedComicPage(page, storedPageIndex, bytes, TotalPages);
    }

    private async Task DisposeCoreAsync()
    {
        if (_reader is not null)
        {
            await _reader.DisposeAsync();
        }

        if (_archive is not null)
        {
            await _archive.DisposeAsync();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static ComicPageIndex[] SortPages(IEnumerable<ComicPageIndex> pages)
    {
        var result = new List<ComicPageIndex>(pages);
        result.Sort(
            static (left, right) => NaturalStringComparer.Instance.Compare(left.Name, right.Name)
        );
        return [.. result];
    }

    private sealed record ArchivePage(ComicPageIndex Page, IArchiveEntry Entry);
}

internal sealed record ImportedComicPage(
    ComicPageIndex Page,
    int StoredPageIndex,
    byte[] Bytes,
    int TotalPages
);

internal sealed record ComicArchiveImportResult(
    IReadOnlyList<ComicPageIndex> Pages,
    IReadOnlyList<int> PageFileIndexes,
    Dictionary<string, string>? EmbeddedFields
);
