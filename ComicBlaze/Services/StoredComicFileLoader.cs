using System;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;

namespace ComicBlaze.Services;

internal static class StoredComicFileLoader
{
    public static async Task<StoredComicInfo> ImportAsync(
        IBrowserFile file,
        ComicOpfsStorage storage,
        LogLevel logLevel,
        Func<ComicImportProgress, Task> reportProgress,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(reportProgress);

        await storage.InitializeForImportAsync(logLevel);
        var archiveBytes = await ComicArchiveFileLoader.ReadArchiveAsync(file, cancellationToken);
        await reportProgress(new ComicImportProgress("Opening archive", null, 0, 0));
        var comicId = await storage.BeginImportAsync(file.Name, archiveBytes, cancellationToken);
        try
        {
            var completedPages = 0;
            while (await storage.ExtractImportPageAsync(comicId, cancellationToken) is { } page)
            {
                completedPages++;
                await reportProgress(
                    new ComicImportProgress("Importing", page.Name, completedPages, page.TotalPages)
                );
            }

            await reportProgress(
                new ComicImportProgress("Finalizing", null, completedPages, completedPages)
            );
            cancellationToken.ThrowIfCancellationRequested();
            // Once the manifest write starts, let the worker finish publishing the import.
            return await storage.CompleteImportAsync(comicId, CancellationToken.None);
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
