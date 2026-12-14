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

    public static LogLevel LogLevel { get; set; } = LogLevel.Warning;

    public static async Task<string> BeginImportAsync(string fileName, byte[] archiveBytes)
    {
        var directoryName = await CreateComicDirectoryAsync(fileName);
        try
        {
            await EnsureDirectory(PagesDirectory(directoryName));
            Log(LogLevel.Information, $"Preparing OPFS storage for {fileName}.");
            var importer = await ComicArchiveImporter.OpenAsync(
                new MemoryStream(archiveBytes, writable: false),
                fileName
            );
            // A reused directory name must not make an old link or import identify a new comic.
            var id = $"{directoryName}/{Guid.NewGuid():N}";
            Imports.Add(id, new PendingImport(fileName, archiveBytes.LongLength, importer));
            return id;
        }
        catch
        {
            try
            {
                await RemoveDirectory(RootPath, directoryName, ignoreMissing: true);
            }
            catch (Exception error)
            {
                Log(LogLevel.Warning, $"Unable to remove an incomplete import: {error.Message}");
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

        await WriteBytes(
            PagesDirectory(GetDirectoryName(id)),
            PageFileName(page.StoredPageIndex),
            page.Bytes
        );
        return new ComicImportPage(page.Page.Name, page.TotalPages);
    }

    public static async Task<StoredComicInfo> CompleteImportAsync(string id)
    {
        var import = Imports[id];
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
            result.PageFileIndexes,
            ComicMetadataReader.Resolve(import.Name, result.EmbeddedFields)
        );
        var json = JsonSerializer.Serialize(
            manifest,
            ComicWorkerJsonContext.Default.StoredComicInfo
        );
        await WriteText(ComicDirectory(GetDirectoryName(id)), ManifestFileName, json);
        Imports.Remove(id);
        Log(
            LogLevel.Information,
            $"Stored {manifest.ExtractedPageCount} extracted pages for {manifest.Name}."
        );
        return manifest;
    }

    public static async Task AbortImportAsync(string id)
    {
        if (!Imports.Remove(id, out var import))
        {
            return;
        }

        try
        {
            await import.Importer.DisposeAsync();
        }
        finally
        {
            await RemoveDirectory(RootPath, GetDirectoryName(id), ignoreMissing: true);
        }
    }

    public static async Task<StoredComicInfo> OpenComicAsync(string id)
    {
        var manifest = await ReadManifestAsync(GetDirectoryName(id));
        return manifest?.Id == id
            ? WithMetadata(manifest)
            : throw new InvalidDataException("This comic import is missing or incomplete.");
    }

    // Keep stored image buffers in the browser so postMessage can transfer them directly.
    public static async Task<JSObject> GetPageAsync(string id, int index)
    {
        await OpenComicAsync(id);
        return await ReadPage(PagesDirectory(GetDirectoryName(id)), PageFileName(index));
    }

    public static async Task<StoredComicInfo[]> ListComicsAsync()
    {
        var directoryNames = JsonSerializer.Deserialize(
            await ListDirectories(RootPath),
            ComicWorkerJsonContext.Default.StringArray
        ) ?? [];
        var comics = new List<StoredComicInfo>(directoryNames.Length);
        foreach (var directoryName in directoryNames)
        {
            try
            {
                if (await ReadManifestAsync(directoryName) is { } manifest)
                {
                    comics.Add(WithMetadata(manifest));
                }
            }
            catch (Exception error)
            {
                Log(
                    LogLevel.Warning,
                    $"Ignoring unreadable stored comic {directoryName}: {error.Message}"
                );
            }
        }

        return comics
            .OrderByDescending(static comic => comic.StoredAt, StringComparer.Ordinal)
            .ToArray();
    }

    // Earlier imports stored only the images and original filename.
    private static StoredComicInfo WithMetadata(StoredComicInfo comic) =>
        comic.Metadata is null
            ? comic with
            {
                Metadata = ComicMetadataReader.Resolve(comic.Name),
            }
            : comic;

    public static async Task DeleteComicAsync(string id)
    {
        await OpenComicAsync(id);
        await RemoveDirectory(RootPath, GetDirectoryName(id), ignoreMissing: false);
        Log(LogLevel.Information, $"Deleted stored comic {id}.");
    }

    private static async Task<string> CreateComicDirectoryAsync(string fileName)
    {
        var name = fileName.Replace('/', '_').Replace('\\', '_').Replace('\0', '_');
        if (name is "." or "..")
        {
            name = "_" + name;
        }

        var extension = Path.GetExtension(name);
        var stem = name[..(name.Length - extension.Length)];
        var directoryName = name;
        for (var suffix = 2; !await TryCreateDirectory(RootPath, directoryName); suffix++)
        {
            directoryName = $"{stem} ({suffix.ToString(CultureInfo.InvariantCulture)}){extension}";
        }

        return directoryName;
    }

    private static async Task<StoredComicInfo?> ReadManifestAsync(string directoryName)
    {
        var json = await ReadText(ComicDirectory(directoryName), ManifestFileName);
        if (json is null)
        {
            return null;
        }

        var manifest = JsonSerializer.Deserialize(
            json,
            ComicWorkerJsonContext.Default.StoredComicInfo
        );
        return
            manifest?.Pages is { } pages
            && manifest.ExtractedPageCount == pages.Count
            && manifest.Id?.StartsWith(directoryName + "/", StringComparison.Ordinal) == true
            ? manifest
            : null;
    }

    private static string GetDirectoryName(string id)
    {
        var separator = id.IndexOf('/');
        return separator > 0
            ? id[..separator]
            : throw new InvalidDataException(
                "This comic link does not use the current storage format."
            );
    }

    private static string[] ComicDirectory(string directoryName) => [StorageRoot, directoryName];

    private static string[] PagesDirectory(string directoryName) =>
        [StorageRoot, directoryName, "pages"];

    private static string PageFileName(int index) =>
        index.ToString(CultureInfo.InvariantCulture) + ".page";

    [JSImport("ensureDirectory", "comic-worker")]
    private static partial Task EnsureDirectory(string[] path);

    [JSImport("tryCreateDirectory", "comic-worker")]
    private static partial Task<bool> TryCreateDirectory(string[] parentPath, string name);

    [JSImport("readText", "comic-worker")]
    private static partial Task<string?> ReadText(string[] path, string fileName);

    [JSImport("writeFile", "comic-worker")]
    private static partial Task WriteText(string[] path, string fileName, string text);

    [JSImport("readPage", "comic-worker")]
    private static partial Task<JSObject> ReadPage(string[] path, string fileName);

    [JSImport("writeFile", "comic-worker")]
    private static partial Task WriteBytes(string[] path, string fileName, byte[] bytes);

    [JSImport("listDirectories", "comic-worker")]
    private static partial Task<string> ListDirectories(string[] path);

    [JSImport("removeDirectory", "comic-worker")]
    private static partial Task RemoveDirectory(
        string[] parentPath,
        string name,
        bool ignoreMissing
    );

    private static void Log(LogLevel level, string message)
    {
        if (level >= LogLevel)
        {
            WriteLog(level == LogLevel.Warning ? "warn" : "info", message);
        }
    }

    [JSImport("log", "comic-worker")]
    private static partial void WriteLog(string method, string message);

    private sealed record PendingImport(
        string Name,
        long ArchiveBytes,
        ComicArchiveImporter Importer
    );
}
