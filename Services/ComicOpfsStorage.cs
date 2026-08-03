using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public sealed class ComicOpfsStorage : IAsyncDisposable
{
    private readonly IJSRuntime _javascript;
    private IJSObjectReference? _module;
    private bool _initialized;

    public ComicOpfsStorage(IJSRuntime javascript)
    {
        _javascript = javascript;
    }

    public bool IsInitialized => _initialized;

    public async Task InitializeAsync(LogLevel logLevel)
    {
        if (_initialized)
        {
            await SetLogLevelAsync(logLevel);
            return;
        }

        _module = await _javascript.InvokeAsync<IJSObjectReference>("import", "./js/comic-opfs-client.js");
        var diagnostics = await _module.InvokeAsync<ComicStorageDiagnostics>("initialize", (int)logLevel);
        if (!diagnostics.IsSupported)
        {
            throw new NotSupportedException("This browser does not support the Origin Private File System.");
        }

        _initialized = true;
    }

    public async Task<OpfsComicReader> ImportAsync(
        string fileName,
        byte[] archiveBytes,
        LogLevel logLevel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(archiveBytes);

        await InitializeAsync(logLevel);
        var manifest = await Module.InvokeAsync<StoredComicInfo>("importComic", cancellationToken, fileName, archiveBytes);
        return new OpfsComicReader(this, manifest);
    }

    public async Task<OpfsComicReader> OpenAsync(
        string comicId,
        LogLevel logLevel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(comicId);

        await InitializeAsync(logLevel);
        var manifest = await Module.InvokeAsync<StoredComicInfo>("openComic", cancellationToken, comicId);
        return new OpfsComicReader(this, manifest);
    }

    public async Task<byte[]> GetPageAsync(string comicId, int pageIndex, CancellationToken cancellationToken = default)
    {
        return await Module.InvokeAsync<byte[]>("getPage", cancellationToken, comicId, pageIndex);
    }

    public async Task CloseAsync(string comicId)
    {
        if (_initialized)
        {
            await Module.InvokeVoidAsync("closeComic", comicId);
        }
    }

    public async Task<IReadOnlyList<StoredComicInfo>> ListAsync(LogLevel logLevel, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(logLevel);
        return await Module.InvokeAsync<StoredComicInfo[]>("listComics", cancellationToken);
    }

    public async Task DeleteAsync(string comicId, CancellationToken cancellationToken = default)
    {
        await Module.InvokeVoidAsync("deleteComic", cancellationToken, comicId);
    }

    public async Task<ComicStorageDiagnostics> GetDiagnosticsAsync(LogLevel logLevel, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(logLevel);
        return await Module.InvokeAsync<ComicStorageDiagnostics>("getDiagnostics", cancellationToken);
    }

    public async Task<bool> RequestPersistentStorageAsync(LogLevel logLevel, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(logLevel);
        return await Module.InvokeAsync<bool>("requestPersistentStorage", cancellationToken);
    }

    public async Task SetLogLevelAsync(LogLevel logLevel)
    {
        if (_initialized)
        {
            await Module.InvokeVoidAsync("setLogLevel", (int)logLevel);
        }
    }

    private IJSObjectReference Module => _module
        ?? throw new InvalidOperationException("The OPFS worker has not been initialized.");

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("dispose");
            }
            finally
            {
                await _module.DisposeAsync();
                _module = null;
                _initialized = false;
            }
        }
    }
}
