using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components.Forms;

namespace ComicBlaze.Services;

internal static class ComicArchiveFileLoader
{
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
