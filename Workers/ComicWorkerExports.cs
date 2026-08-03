using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using ComicBlaze.Components;

namespace ComicBlaze.Workers;

[SupportedOSPlatform("browser")]
public static partial class ComicWorkerExports
{
    private static readonly ConcurrentDictionary<string, ComicReader> Readers = new(StringComparer.Ordinal);

    [JSExport]
    public static string OpenArchive(string comicId, byte[] archiveBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comicId);
        ArgumentNullException.ThrowIfNull(archiveBytes);

        CloseArchive(comicId);
        var reader = new ComicReader(new MemoryStream(archiveBytes, writable: false));
        if (!Readers.TryAdd(comicId, reader))
        {
            reader.Dispose();
            throw new InvalidOperationException("The comic archive could not be opened in the worker.");
        }

        return JsonSerializer.Serialize(reader.Index);
    }

    [JSExport]
    public static byte[] GetPage(string comicId, int pageIndex)
    {
        if (!Readers.TryGetValue(comicId, out var reader))
        {
            throw new InvalidOperationException("The comic is not open in the worker.");
        }

        var page = reader.GetPageByIndexSynchronously(pageIndex);
        return page?.Bytes ?? [];
    }

    [JSExport]
    public static void CloseArchive(string comicId)
    {
        if (Readers.TryRemove(comicId, out var reader))
        {
            reader.Dispose();
        }
    }
}
