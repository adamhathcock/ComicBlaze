using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using ComicBlaze.Workers;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public sealed class ComicOpfsStorage : IAsyncDisposable
{
    private readonly IJSRuntime _javascript;
    private readonly SemaphoreSlim _initializationLock = new(1, 1);
    private IJSObjectReference? _module;
    private bool _initialized;

    private readonly ComicReadingProgress _progress;

    private readonly ComicMetadataEdits _edits;

    public ComicOpfsStorage(IJSRuntime javascript, ComicReadingProgress progress, ComicMetadataEdits edits)
    {
        _javascript = javascript;
        _progress = progress;
        _edits = edits;
    }

    public bool IsInitialized => _initialized;

    public async Task InitializeAsync(LogLevel logLevel)
    {
        await _initializationLock.WaitAsync();
        try
        {
            if (_initialized)
            {
                await SetLogLevelAsync(logLevel);
                return;
            }

            _module = await _javascript.ImportModuleAsync("./js/comic-opfs-client.js");
            var diagnostics = await _module.InvokeBrowserAsync<ComicStorageDiagnostics>(
                "initialize",
                (int)logLevel
            );
            if (!diagnostics.IsSupported)
            {
                throw new NotSupportedException(
                    "This browser does not support the Origin Private File System."
                );
            }

            _initialized = true;
        }
        catch
        {
            if (_module is not null)
            {
                await _module.DisposeAsync();
                _module = null;
            }

            throw;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    internal async Task InitializeForImportAsync(LogLevel logLevel)
    {
        try
        {
            await InitializeAsync(logLevel);
        }
        catch (Exception exception) when (exception is JSException or NotSupportedException)
        {
            throw new ComicLibraryStorageException(
                false,
                "Library storage is unavailable.",
                exception
            );
        }
    }

    internal ValueTask<string> BeginImportAsync(
        string fileName,
        byte[] archiveBytes,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        cancellationToken.ThrowIfCancellationRequested();
        return InvokeImportAsync<string>("beginImport", null, fileName, archiveBytes);
    }

    internal ValueTask<ComicImportPage?> ExtractImportPageAsync(
        string comicId,
        CancellationToken cancellationToken
    )
    {
        return InvokeImportAsync<ComicImportPage?>("extractImportPage", cancellationToken, comicId);
    }

    internal ValueTask<StoredComicInfo> CompleteImportAsync(
        string comicId,
        CancellationToken cancellationToken
    )
    {
        return InvokeImportAsync<StoredComicInfo>("completeImport", cancellationToken, comicId);
    }

    private async ValueTask<T> InvokeImportAsync<T>(
        string operation,
        CancellationToken? cancellationToken,
        params object?[] args
    )
    {
        var result = await Module.InvokeBrowserAsync<ImportResponse<T>>(
            operation,
            cancellationToken,
            args
        );
        if (result.StorageFailure is not null)
        {
            throw new ComicLibraryStorageException(
                result.StorageFailure == "quota",
                result.Message
            );
        }

        return result.Value;
    }

    public async Task AbortImportAsync(string comicId)
    {
        if (_initialized)
        {
            await Module.InvokeBrowserVoidAsync("abortImport", comicId);
        }
    }

    public async Task<OpfsComicReader> OpenAsync(
        string comicId,
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comicId);

        await InitializeAsync(logLevel);
        var manifest = await Module.InvokeBrowserAsync<StoredComicInfo>(
            "openComic",
            cancellationToken,
            comicId
        );
        return new OpfsComicReader(this, await LoadPersonalDataAsync(manifest));
    }

    private async ValueTask<StoredComicInfo> LoadPersonalDataAsync(StoredComicInfo comic)
    {
        var bookmark = await _progress.GetPageIndexAsync(comic.Id, comic.Pages.Count);
        return await _edits.LoadAsync(comic with { Bookmark = bookmark });
    }

    public async Task<byte[]> GetPageAsync(
        string comicId,
        int pageIndex,
        CancellationToken cancellationToken = default
    )
    {
        return await Module.InvokeBrowserAsync<byte[]>(
            "getPage",
            cancellationToken,
            comicId,
            pageIndex
        );
    }

    public async Task<IReadOnlyList<StoredComicInfo>> ListAsync(
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        await InitializeAsync(logLevel);
        var comics = await Module.InvokeBrowserAsync<StoredComicInfo[]>("listComics", cancellationToken);
        for (var i = 0; i < comics.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            comics[i] = await LoadPersonalDataAsync(comics[i]);
        }
        return comics;
    }

    public async Task DeleteAsync(string comicId, CancellationToken cancellationToken = default)
    {
        await Module.InvokeBrowserVoidAsync("deleteComic", cancellationToken, comicId);
        await _progress.ForgetAsync(comicId);
        await _edits.ForgetAsync(comicId);
    }

    public async Task<ComicStorageDiagnostics> GetDiagnosticsAsync(
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        await InitializeAsync(logLevel);
        return await Module.InvokeBrowserAsync<ComicStorageDiagnostics>(
            "getDiagnostics",
            cancellationToken
        );
    }

    public async Task<bool> RequestPersistentStorageAsync(
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        await InitializeAsync(logLevel);
        return await Module.InvokeBrowserAsync<bool>("requestPersistentStorage", cancellationToken);
    }

    public async Task SetLogLevelAsync(LogLevel logLevel)
    {
        if (_initialized)
        {
            await Module.InvokeBrowserVoidAsync("setLogLevel", (int)logLevel);
        }
    }

    private IJSObjectReference Module =>
        _module ?? throw new InvalidOperationException("The OPFS worker has not been initialized.");

    private sealed record ImportResponse<T>(T Value, string? StorageFailure, string? Message);

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeBrowserVoidAsync("dispose");
            }
            finally
            {
                await _module.DisposeAsync();
                _module = null;
                _initialized = false;
            }
        }

        _initializationLock.Dispose();
    }
}

internal sealed class ComicLibraryStorageException(
    bool isQuotaExceeded,
    string? message,
    Exception? innerException = null
) : Exception(message, innerException)
{
    public bool IsQuotaExceeded { get; } = isQuotaExceeded;
}
