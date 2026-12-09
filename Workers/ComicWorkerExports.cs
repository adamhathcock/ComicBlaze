using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ComicBlaze.Components;

namespace ComicBlaze.Workers;

[SupportedOSPlatform("browser")]
public static partial class ComicWorkerExports
{
    private static readonly Dictionary<string, ComicReader> Readers = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, ComicArchiveImporter> Importers = new(StringComparer.Ordinal);

    [JSExport]
    public static async Task<string> OpenArchive(string id, string fileName, byte[] bytes)
    {
        var reader = await ComicReader.OpenAsync(new MemoryStream(bytes, writable: false), fileName);
        if (reader.Index.Count == 0)
        {
            await reader.DisposeAsync();
            throw new InvalidDataException("The archive does not contain a supported image page.");
        }

        try
        {
            var index = JsonSerializer.Serialize(reader.Index, ComicWorkerJsonContext.Default.IReadOnlyListComicPageIndex);
            Readers.Add(id, reader);
            return index;
        }
        catch
        {
            await reader.DisposeAsync();
            throw;
        }
    }

    [JSExport]
    public static async Task GetArchivePage(string id, int index)
    {
        var page = await Readers[id].GetPageByIndex(index)
            ?? throw new ArgumentOutOfRangeException(nameof(index));
        SetArchivePage(page.Bytes);
    }

    [JSExport]
    public static async Task CloseArchive(string id)
    {
        if (Readers.Remove(id, out var reader))
        {
            await reader.DisposeAsync();
        }
    }

    [JSExport]
    public static async Task OpenImport(string id, string fileName, byte[] bytes)
    {
        var importer = await ComicArchiveImporter.OpenAsync(new MemoryStream(bytes, writable: false), fileName);
        Importers.Add(id, importer);
    }

    [JSExport]
    public static async Task<string?> ExtractImportPage(string id)
    {
        if (await Importers[id].GetNextPageAsync() is not { } page)
        {
            return null;
        }

        await WritePage(id, page.StoredPageIndex, page.Bytes);
        return JsonSerializer.Serialize(
            new ComicImportPage(page.Page.Name, page.TotalPages),
            ComicWorkerJsonContext.Default.ComicImportPage);
    }

    [JSExport]
    public static string CompleteImport(string id)
    {
        var result = Importers[id].Complete();
        return JsonSerializer.Serialize(result, ComicWorkerJsonContext.Default.ComicArchiveImportResult);
    }

    [JSExport]
    public static async Task CloseImport(string id)
    {
        if (Importers.Remove(id, out var importer))
        {
            await importer.DisposeAsync();
        }
    }

    [JSImport("writePage", "comic-worker")]
    private static partial Task WritePage(string id, int pageIndex, byte[] bytes);

    [JSImport("setArchivePage", "comic-worker")]
    private static partial void SetArchivePage(byte[] bytes);
}

internal sealed record ComicImportPage(string Name, int TotalPages);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IReadOnlyList<ComicPageIndex>))]
[JsonSerializable(typeof(ComicImportPage))]
[JsonSerializable(typeof(ComicArchiveImportResult))]
internal sealed partial class ComicWorkerJsonContext : JsonSerializerContext;
