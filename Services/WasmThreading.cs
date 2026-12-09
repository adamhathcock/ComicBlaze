using System;
using System.Threading.Tasks;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public sealed class WasmThreading : IAsyncDisposable
{
    private readonly IJSRuntime _javascript;
    private IJSObjectReference? _module;
    private bool _verified;

    public WasmThreading(IJSRuntime javascript)
    {
        _javascript = javascript;
    }

    public async Task VerifyAsync()
    {
        if (_verified)
        {
            return;
        }

        _module ??= await _javascript.InvokeAsync<IJSObjectReference>("import", "./js/wasm-threading.js");
        await _module.InvokeVoidAsync("assertAvailable");
        _verified = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.DisposeAsync();
            _module = null;
        }
    }
}
