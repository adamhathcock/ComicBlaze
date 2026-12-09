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

    [JSExport]
    public static async Task<string> OpenArchive(string id, string fileName, byte[] bytes)
    {
        var reader = await ComicReader.OpenAsync(
            new MemoryStream(bytes, writable: false),
            fileName
        );
        if (reader.Index.Count == 0)
        {
            await reader.DisposeAsync();
            throw new InvalidDataException("The archive does not contain a supported image page.");
        }

        try
        {
            var index = JsonSerializer.Serialize(
                reader.Index,
                ComicWorkerJsonContext.Default.IReadOnlyListComicPageIndex
            );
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
        SetPageBytes(page.Bytes);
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
    public static async Task<string> BeginImport(string fileName, byte[] bytes)
    {
        var id = await ComicWorkerLibrary.BeginImportAsync(fileName, bytes);
        return JsonSerializer.Serialize(id, ComicWorkerJsonContext.Default.String);
    }

    [JSExport]
    public static async Task<string?> ExtractImportPage(string id)
    {
        var page = await ComicWorkerLibrary.ExtractImportPageAsync(id);
        return page is null
            ? null
            : JsonSerializer.Serialize(page, ComicWorkerJsonContext.Default.ComicImportPage);
    }

    [JSExport]
    public static async Task<string> CompleteImport(string id)
    {
        var manifest = await ComicWorkerLibrary.CompleteImportAsync(id);
        return JsonSerializer.Serialize(manifest, ComicWorkerJsonContext.Default.StoredComicInfo);
    }

    [JSExport]
    public static Task AbortImport(string id) => ComicWorkerLibrary.AbortImportAsync(id);

    [JSExport]
    public static async Task<string> OpenComic(string id)
    {
        var manifest = await ComicWorkerLibrary.OpenComicAsync(id);
        return JsonSerializer.Serialize(manifest, ComicWorkerJsonContext.Default.StoredComicInfo);
    }

    [JSExport]
    public static Task GetPage(string id, int index) => ComicWorkerLibrary.GetPageAsync(id, index);

    [JSExport]
    public static async Task<string> ListComics()
    {
        var comics = await ComicWorkerLibrary.ListComicsAsync();
        return JsonSerializer.Serialize(
            comics,
            ComicWorkerJsonContext.Default.StoredComicInfoArray
        );
    }

    [JSExport]
    public static Task DeleteComic(string id) => ComicWorkerLibrary.DeleteComicAsync(id);

    [JSImport("setPageBytes", "comic-worker")]
    private static partial void SetPageBytes(byte[] bytes);
}

internal sealed record ComicImportPage(string Name, int TotalPages);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IReadOnlyList<ComicPageIndex>))]
[JsonSerializable(typeof(ComicImportPage))]
[JsonSerializable(typeof(StoredComicInfo[]))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class ComicWorkerJsonContext : JsonSerializerContext;
