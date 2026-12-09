using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.Extensions.Logging;

namespace ComicBlaze.Workers;

[SupportedOSPlatform("browser")]
internal static partial class ComicWorkerLibrary
{
    private const string StorageRoot = "comic-blaze";
    private const string ManifestFileName = "manifest.json";
    private static readonly string[] RootPath = [StorageRoot];
    private static readonly Dictionary<string, PendingImport> Imports = new(StringComparer.Ordinal);

    public static async Task<string> BeginImportAsync(string fileName, byte[] archiveBytes)
    {
        var id = Guid.NewGuid().ToString();
        var importer = await ComicArchiveImporter.OpenAsync(
            new MemoryStream(archiveBytes, writable: false),
            fileName
        );
        Imports.Add(id, new PendingImport(fileName, archiveBytes.LongLength, importer));
        try
        {
            await EnsureDirectory(PagesDirectory(id));
            Log((int)LogLevel.Information, $"Preparing OPFS storage for {fileName}.");
            return id;
        }
        catch
        {
            try
            {
                await AbortImportAsync(id);
            }
            catch (Exception error)
            {
                Log(
                    (int)LogLevel.Warning,
                    $"Unable to remove an incomplete import: {error.Message}"
                );
            }

            throw;
        }
    }

    public static async Task<ComicImportPage?> ExtractImportPageAsync(string id)
    {
        if (await Imports[id].Importer.GetNextPageAsync() is not { } page)
        {
            return null;
        }

        await WriteBytes(PagesDirectory(id), PageFileName(page.StoredPageIndex), page.Bytes);
        return new ComicImportPage(page.Page.Name, page.TotalPages);
    }

    public static async Task<StoredComicInfo> CompleteImportAsync(string id)
    {
        var import = Imports[id];
        Imports.Remove(id);
        ComicArchiveImportResult result;
        await using (var importer = import.Importer)
        {
            result = importer.Complete();
        }

        if (result.Pages.Count == 0)
        {
            throw new InvalidDataException("The archive does not contain a supported image page.");
        }

        var manifest = new StoredComicInfo(
            id,
            import.Name,
            import.ArchiveBytes,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            result.Pages,
            result.Pages.Count,
            result.PageFileIndexes
        );
        var json = JsonSerializer.Serialize(
            manifest,
            ComicWorkerJsonContext.Default.StoredComicInfo
        );
        await WriteText(ComicDirectory(id), ManifestFileName, json);
        Log(
            (int)LogLevel.Information,
            $"Stored {manifest.ExtractedPageCount} extracted pages for {manifest.Name}."
        );
        return manifest;
    }

    public static async Task AbortImportAsync(string id)
    {
        try
        {
            if (Imports.Remove(id, out var import))
            {
                await import.Importer.DisposeAsync();
            }
        }
        finally
        {
            await RemoveDirectory(RootPath, id, ignoreMissing: true);
        }
    }

    public static async Task<StoredComicInfo> OpenComicAsync(string id)
    {
        return await ReadManifestAsync(id)
            ?? throw new InvalidDataException("This comic import is missing or incomplete.");
    }

    public static Task GetPageAsync(string id, int index)
    {
        return ReadPage(PagesDirectory(id), PageFileName(index));
    }

    public static async Task<StoredComicInfo[]> ListComicsAsync()
    {
        var json = await ListDirectories(RootPath);
        var ids = JsonSerializer.Deserialize(json, ComicWorkerJsonContext.Default.StringArray)
            ?? [];
        var comics = new List<StoredComicInfo>(ids.Length);
        foreach (var id in ids)
        {
            try
            {
                if (await ReadManifestAsync(id) is { } manifest)
                {
                    comics.Add(manifest);
                }
            }
            catch (Exception error)
            {
                Log(
                    (int)LogLevel.Warning,
                    $"Ignoring unreadable stored comic {id}: {error.Message}"
                );
            }
        }

        return comics
            .OrderByDescending(static comic => comic.StoredAt, StringComparer.Ordinal)
            .ToArray();
    }

    public static async Task DeleteComicAsync(string id)
    {
        await RemoveDirectory(RootPath, id, ignoreMissing: false);
        Log((int)LogLevel.Information, $"Deleted stored comic {id}.");
    }

    private static async Task<StoredComicInfo?> ReadManifestAsync(string id)
    {
        var json = await ReadText(ComicDirectory(id), ManifestFileName);
        if (json is null)
        {
            return null;
        }

        var manifest = JsonSerializer.Deserialize(
            json,
            ComicWorkerJsonContext.Default.StoredComicInfo
        );
        return manifest?.Pages is { } pages && manifest.ExtractedPageCount == pages.Count
            ? manifest
            : null;
    }

    private static string[] ComicDirectory(string id) => [StorageRoot, id];

    private static string[] PagesDirectory(string id) => [StorageRoot, id, "pages"];

    private static string PageFileName(int index) =>
        index.ToString(CultureInfo.InvariantCulture) + ".page";

    [JSImport("ensureDirectory", "comic-worker")]
    private static partial Task EnsureDirectory(string[] path);

    [JSImport("readText", "comic-worker")]
    private static partial Task<string?> ReadText(string[] path, string fileName);

    [JSImport("writeText", "comic-worker")]
    private static partial Task WriteText(string[] path, string fileName, string text);

    [JSImport("readPage", "comic-worker")]
    private static partial Task ReadPage(string[] path, string fileName);

    [JSImport("writeBytes", "comic-worker")]
    private static partial Task WriteBytes(string[] path, string fileName, byte[] bytes);

    [JSImport("listDirectories", "comic-worker")]
    private static partial Task<string> ListDirectories(string[] path);

    [JSImport("removeDirectory", "comic-worker")]
    private static partial Task RemoveDirectory(
        string[] parentPath,
        string name,
        bool ignoreMissing
    );

    [JSImport("log", "comic-worker")]
    private static partial void Log(int level, string message);

    private sealed record PendingImport(
        string Name,
        long ArchiveBytes,
        ComicArchiveImporter Importer
    );
}
