using System;
using System.Threading.Tasks;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal sealed class BrowserObjectUrlManager : IAsyncDisposable
{
    private readonly IJSRuntime _javascript;
    private IJSObjectReference? _module;
    private string? _currentUrl;

    public BrowserObjectUrlManager(IJSRuntime javascript)
    {
        _javascript = javascript;
    }

    public string? CurrentUrl => _currentUrl;

    public async Task InitializeAsync()
    {
        _module ??= await _javascript.ImportModuleAsync("./js/object-url.js");
    }

    public async Task<bool> ReplaceAsync(
        byte[] bytes,
        string contentType,
        Func<bool> isCurrentRequest
    )
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(isCurrentRequest);

        var module = _module
            ?? throw new InvalidOperationException("The browser image loader is not ready.");
        var newUrl = await module.InvokeBrowserAsync<string>("createObjectUrl", bytes, contentType);

        if (!isCurrentRequest())
        {
            await module.InvokeBrowserVoidAsync("revokeObjectUrl", newUrl);
            return false;
        }

        var previousUrl = _currentUrl;
        _currentUrl = newUrl;
        if (previousUrl is not null)
        {
            await module.InvokeBrowserVoidAsync("revokeObjectUrl", previousUrl);
        }

        return true;
    }

    public async Task RevokeAsync()
    {
        var url = _currentUrl;
        _currentUrl = null;
        if (url is not null && _module is not null)
        {
            await _module.InvokeBrowserVoidAsync("revokeObjectUrl", url);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await RevokeAsync();
        }
        finally
        {
            if (_module is not null)
            {
                await _module.DisposeAsync();
                _module = null;
            }
        }
    }
}
