using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace ComicBlaze.Services;

internal static class ComicArchiveFileLoader
{
    public static async Task<ComicReader> OpenAsync(IBrowserFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        MemoryStream? archiveStream = new MemoryStream();
        ComicReader? reader = null;
        try
        {
            await using var uploadedArchive = file.OpenReadStream(file.Size, cancellationToken);
            await uploadedArchive.CopyToAsync(archiveStream, cancellationToken);
            archiveStream.Position = 0;

            reader = await ComicReader.OpenAsync(archiveStream, file.Name, cancellationToken: cancellationToken);
            archiveStream = null; // ComicReader now owns the stream.
            if (reader.Index.Count == 0)
            {
                throw new InvalidDataException("The archive does not contain a supported image page.");
            }

            var result = reader;
            reader = null;
            return result;
        }
        finally
        {
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }

            archiveStream?.Dispose();
        }
    }
}
