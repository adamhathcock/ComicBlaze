using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;

namespace ComicBlaze.Services;

internal static class StoredComicFileLoader
{
    public static async Task<OpfsComicReader> ImportAsync(
        IBrowserFile file,
        ComicOpfsStorage storage,
        LogLevel logLevel,
        Func<ComicImportProgress, Task> reportProgress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(reportProgress);

        MemoryStream? archiveStream = new MemoryStream();
        try
        {
            await using var uploadedArchive = file.OpenReadStream(file.Size, cancellationToken);
            await uploadedArchive.CopyToAsync(archiveStream, cancellationToken);
            archiveStream.Position = 0;

            await reportProgress(new ComicImportProgress("Opening archive", null, 0, 0));
            await using var importer = await ComicArchiveImporter.OpenAsync(archiveStream, file.Name, cancellationToken);
            archiveStream = null; // The importer transferred ownership to SharpCompress.

            var comicId = await storage.BeginImportAsync(file.Name, file.Size, logLevel, cancellationToken);
            try
            {
                var completedPages = 0;
                while (await importer.GetNextPageAsync(cancellationToken) is { } page)
                {
                    await reportProgress(new ComicImportProgress("Extracting", page.Page.Name, completedPages, page.TotalPages));
                    await reportProgress(new ComicImportProgress("Writing", page.Page.Name, completedPages, page.TotalPages));
                    await storage.WritePageAsync(comicId, page.StoredPageIndex, page.Bytes, cancellationToken);
                    completedPages++;
                    await reportProgress(new ComicImportProgress("Writing", page.Page.Name, completedPages, page.TotalPages));
                }

                var result = importer.Complete();
                if (result.Pages.Count == 0)
                {
                    throw new InvalidDataException("The archive does not contain a supported image page.");
                }

                var manifest = new StoredComicInfo(
                    comicId,
                    file.Name,
                    file.Size,
                    DateTimeOffset.UtcNow.ToString("O"),
                    result.Pages,
                    result.Pages.Count,
                    result.PageFileIndexes);
                await reportProgress(new ComicImportProgress("Finalizing", null, completedPages, result.Pages.Count));
                await storage.CompleteImportAsync(manifest, cancellationToken);
                return new OpfsComicReader(storage, manifest);
            }
            catch
            {
                try
                {
                    await storage.AbortImportAsync(comicId);
                }
                catch
                {
                    // Preserve the extraction or write failure that caused the cleanup.
                }

                throw;
            }
        }
        finally
        {
            archiveStream?.Dispose();
        }
    }
}
