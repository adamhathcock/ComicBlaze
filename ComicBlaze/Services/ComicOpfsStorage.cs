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
    private readonly ILogger<ComicOpfsStorage> _logger;
    private readonly ComicReadingProgress _progress;
    private readonly ComicMetadataEdits _edits;
    private readonly SemaphoreSlim _workerLock = new(1, 1);
    private IJSObjectReference? _module;
    private LogLevel _logLevel;

    public ComicOpfsStorage(
        IJSRuntime javascript,
        ILogger<ComicOpfsStorage> logger,
        ComicReadingProgress progress,
        ComicMetadataEdits edits
    )
    {
        _javascript = javascript;
        _logger = logger;
        _progress = progress;
        _edits = edits;
    }

    public bool IsInitialized => _module is not null;

    public async Task InitializeAsync(LogLevel logLevel)
    {
        await _workerLock.WaitAsync();
        try
        {
            _logLevel = logLevel;
            if (IsInitialized)
            {
                return;
            }

            _module = await _javascript.ImportModuleAsync("./js/comic-opfs-client.js");
            if (!await _module.InvokeBrowserAsync<bool>("supportsOpfs"))
            {
                throw new NotSupportedException(
                    "This browser does not support the Origin Private File System."
                );
            }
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
            _workerLock.Release();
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
        // Once sent, wait for the ID so the caller can abort a cancelled import.
        return RequestAsync<string>(
            nameof(ComicWorkerExports.BeginImport),
            CancellationToken.None,
            fileName,
            archiveBytes
        );
    }

    internal ValueTask<ComicImportPage?> ExtractImportPageAsync(
        string comicId,
        CancellationToken cancellationToken
    )
    {
        return RequestAsync<ComicImportPage?>(
            nameof(ComicWorkerExports.ExtractImportPage),
            cancellationToken,
            comicId
        );
    }

    internal ValueTask<StoredComicInfo> CompleteImportAsync(
        string comicId,
        CancellationToken cancellationToken
    )
    {
        return RequestAsync<StoredComicInfo>(
            nameof(ComicWorkerExports.CompleteImport),
            cancellationToken,
            comicId
        );
    }

    private async ValueTask<T> RequestAsync<T>(
        string command,
        CancellationToken cancellationToken,
        params object[] args
    )
    {
        // Other tabs can reuse a directory name after deletion. Keep the manifest check
        // and the corresponding read or removal together under the browser's Web Lock.
        var lockLibrary =
            command
            is nameof(ComicWorkerExports.AbortImport)
                or nameof(ComicWorkerExports.DeleteComic)
                or nameof(ComicWorkerExports.GetPage);

        await _workerLock.WaitAsync(cancellationToken);
        try
        {
            // Drain the reply before releasing the worker, even if the caller cancels.
            var response = await Module.InvokeBrowserAsync<WorkerResponse<T>>(
                "request",
                command,
                args,
                lockLibrary,
                (int)_logLevel
            );
            // Once a delete succeeds, always remove that import's local edits and bookmark.
            if (command != nameof(ComicWorkerExports.DeleteComic))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            if (response.Error is not null)
            {
                if (_logLevel <= LogLevel.Error)
                {
                    _logger.LogError(
                        "Worker command {Command} failed: {Error}",
                        command,
                        response.Error
                    );
                }

                if (response.StorageError is not null)
                {
                    throw new ComicLibraryStorageException(
                        response.StorageError == "QuotaExceededError",
                        response.Error
                    );
                }

                throw new JSException($"Worker command '{command}' failed: {response.Error}");
            }

            return response.Value;
        }
        finally
        {
            _workerLock.Release();
        }
    }

    public async Task AbortImportAsync(string comicId)
    {
        if (IsInitialized)
        {
            await RequestAsync<object?>(
                nameof(ComicWorkerExports.AbortImport),
                CancellationToken.None,
                comicId
            );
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
        var manifest = await RequestAsync<StoredComicInfo>(
            nameof(ComicWorkerExports.OpenComic),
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
        return await RequestAsync<byte[]>(
            nameof(ComicWorkerExports.GetPage),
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
        var comics = await RequestAsync<StoredComicInfo[]>(
            nameof(ComicWorkerExports.ListComics),
            cancellationToken
        );
        for (var i = 0; i < comics.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            comics[i] = await LoadPersonalDataAsync(comics[i]);
        }
        return comics;
    }

    public async Task DeleteAsync(string comicId, CancellationToken cancellationToken = default)
    {
        await RequestAsync<object?>(
            nameof(ComicWorkerExports.DeleteComic),
            cancellationToken,
            comicId
        );
        await _progress.ForgetAsync(comicId);
        await _edits.ForgetAsync(comicId);
    }

    public async Task<ComicStorageDiagnostics> GetDiagnosticsAsync(
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        await InitializeAsync(logLevel);
        var estimate = await InvokeStorageAsync<StorageEstimate>("estimate", cancellationToken);
        var persistent = await InvokeStorageAsync<bool>("persisted", cancellationToken);
        return new ComicStorageDiagnostics(true, persistent, estimate.Usage, estimate.Quota);
    }

    public async Task<bool> RequestPersistentStorageAsync(
        LogLevel logLevel,
        CancellationToken cancellationToken = default
    )
    {
        await InitializeAsync(logLevel);
        return await InvokeStorageAsync<bool>("persist", cancellationToken);
    }

    private async ValueTask<T> InvokeStorageAsync<T>(string method, CancellationToken token)
    {
        try
        {
            return await _javascript.InvokeAsync<T>($"navigator.storage.{method}", token);
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Browser storage operation '{method}' failed: {exception.Message}",
                exception
            );
        }
    }

    public void SetLogLevel(LogLevel logLevel) => _logLevel = logLevel;

    private IJSObjectReference Module =>
        _module ?? throw new InvalidOperationException("The OPFS worker has not been initialized.");

    private sealed record WorkerResponse<T>(T Value, string? Error, string? StorageError);

    private sealed record StorageEstimate(long Usage, long Quota);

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
            }
        }

        _workerLock.Dispose();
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
