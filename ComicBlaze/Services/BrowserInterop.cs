using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal static class BrowserInterop
{
    public static async ValueTask<IJSObjectReference> ImportModuleAsync(
        this IJSRuntime runtime,
        string path
    )
    {
        try
        {
            return await runtime.InvokeAsync<IJSObjectReference>("import", path);
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Unable to load browser module '{path}': {exception.Message}",
                exception
            );
        }
    }

    public static ValueTask<T> InvokeBrowserAsync<T>(
        this IJSObjectReference module,
        string operation,
        params object?[] args
    )
    {
        return module.InvokeBrowserAsync<T>(operation, null, args);
    }

    public static async ValueTask<T> InvokeBrowserAsync<T>(
        this IJSObjectReference module,
        string operation,
        CancellationToken? cancellationToken,
        params object?[] args
    )
    {
        try
        {
            return cancellationToken is { } token
                ? await module.InvokeAsync<T>(operation, token, args)
                : await module.InvokeAsync<T>(operation, args);
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Browser operation '{operation}' failed: {exception.Message}",
                exception
            );
        }
    }

    public static ValueTask InvokeBrowserVoidAsync(
        this IJSObjectReference module,
        string operation,
        params object?[] args
    )
    {
        return module.InvokeBrowserVoidAsync(operation, null, args);
    }

    public static async ValueTask InvokeBrowserVoidAsync(
        this IJSObjectReference module,
        string operation,
        CancellationToken? cancellationToken,
        params object?[] args
    )
    {
        try
        {
            if (cancellationToken is { } token)
            {
                await module.InvokeVoidAsync(operation, token, args);
            }
            else
            {
                await module.InvokeVoidAsync(operation, args);
            }
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Browser operation '{operation}' failed: {exception.Message}",
                exception
            );
        }
    }
}
