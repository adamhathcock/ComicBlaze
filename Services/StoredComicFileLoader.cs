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

        var archiveBytes = await ComicArchiveFileLoader.ReadArchiveAsync(file, cancellationToken);
        await reportProgress(new ComicImportProgress("Opening archive", null, 0, 0));
        var comicId = await storage.BeginImportAsync(file.Name, archiveBytes, logLevel, cancellationToken);
        try
        {
            var completedPages = 0;
            while (await storage.ExtractImportPageAsync(comicId, cancellationToken) is { } page)
            {
                completedPages++;
                await reportProgress(new ComicImportProgress("Importing", page.Name, completedPages, page.TotalPages));
            }

            var result = await storage.CompleteArchiveImportAsync(comicId, cancellationToken);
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
                // Preserve the import failure that caused the cleanup.
            }

            throw;
        }
    }
}
