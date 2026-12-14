using System.Threading.Tasks;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal static class BrowserInterop
{
    public static IJSInProcessObjectReference CreateImageBlob(
        this IJSInProcessRuntime runtime,
        byte[] bytes,
        string contentType
    )
    {
        try
        {
            return runtime.InvokeConstructor("Blob", new[] { bytes }, new { type = contentType });
        }
        catch (JSException exception)
        {
            throw new JSException("Unable to create a browser image.", exception);
        }
    }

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

    public static async ValueTask<T> InvokeBrowserAsync<T>(
        this IJSObjectReference module,
        string operation,
        params object?[] args
    )
    {
        try
        {
            return await module.InvokeAsync<T>(operation, args);
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Browser operation '{operation}' failed: {exception.Message}",
                exception
            );
        }
    }

    public static async ValueTask InvokeBrowserVoidAsync(
        this IJSObjectReference module,
        string operation,
        params object?[] args
    )
    {
        try
        {
            await module.InvokeVoidAsync(operation, args);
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
