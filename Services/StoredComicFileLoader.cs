using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Forms;

namespace ComicBlaze.Services;

internal static class StoredComicFileLoader
{
    public static async Task<OpfsComicReader> ImportAsync(
        IBrowserFile file,
        ComicOpfsStorage storage,
        ComicLogLevel logLevel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(storage);

        await using var uploadedArchive = file.OpenReadStream(file.Size, cancellationToken);
        using var archiveBytes = new MemoryStream();
        await uploadedArchive.CopyToAsync(archiveBytes, cancellationToken);
        return await storage.ImportAsync(file.Name, archiveBytes.ToArray(), logLevel, cancellationToken);
    }
}
