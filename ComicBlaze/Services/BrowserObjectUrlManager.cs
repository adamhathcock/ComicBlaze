using System;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal sealed class BrowserObjectUrlManager : IDisposable
{
    private readonly IJSInProcessRuntime _javascript;

    public BrowserObjectUrlManager(IJSRuntime javascript)
    {
        _javascript = (IJSInProcessRuntime)javascript;
    }

    public PageImage? Current { get; private set; }

    public PageImage? Facing { get; private set; }

    public async Task<bool> ReplaceAsync(
        ComicReaderPage page,
        ComicReaderPage? facingPage,
        Func<bool> isCurrentRequest
    )
    {
        var previous = Current;
        var previousFacing = Facing;
        PageImage? next = null;
        PageImage? nextFacing = null;
        try
        {
            next = await GetImageAsync(page);
            if (!isCurrentRequest())
            {
                return false;
            }

            nextFacing = facingPage is null ? null : await GetImageAsync(facingPage);
            if (!isCurrentRequest())
            {
                return false;
            }

            Current = next;
            Facing = nextFacing;
            RevokeIfUnused(previous);
            RevokeIfUnused(previousFacing);
            return true;
        }
        finally
        {
            // A superseded or failed load still owns any URLs it created.
            if (!ReferenceEquals(next, previous) && !ReferenceEquals(next, previousFacing))
            {
                RevokeIfUnused(next);
            }

            if (
                !ReferenceEquals(nextFacing, previous)
                && !ReferenceEquals(nextFacing, previousFacing)
            )
            {
                RevokeIfUnused(nextFacing);
            }
        }
    }

    private async ValueTask<PageImage> GetImageAsync(ComicReaderPage page)
    {
        if (Current is { } current && ReferenceEquals(current.Page, page))
        {
            return current;
        }

        if (Facing is { } facing && ReferenceEquals(facing.Page, page))
        {
            return facing;
        }

        PageImage? pending = null;
        try
        {
            using var blob = _javascript.CreateImageBlob(page.Bytes, page.ContentType);
            pending = new PageImage(page, _javascript.Invoke<string>("URL.createObjectURL", blob));
            using var image = _javascript.InvokeConstructor("Image");
            image.SetValue("src", pending.Url);
            await image.InvokeVoidAsync("decode");
            return pending;
        }
        catch
        {
            RevokeIfUnused(pending);
            throw;
        }
    }

    private void RevokeIfUnused(PageImage? image)
    {
        if (image is null || ReferenceEquals(Current, image) || ReferenceEquals(Facing, image))
        {
            return;
        }

        try
        {
            _javascript.InvokeVoid("URL.revokeObjectURL", image.Url);
        }
        catch (JSException exception)
        {
            throw new JSException("Unable to release a page image.", exception);
        }
    }

    public void Clear()
    {
        var current = Current;
        var facing = Facing;
        Current = null;
        Facing = null;
        RevokeIfUnused(current);
        RevokeIfUnused(facing);
    }

    public void Dispose() => Clear();

    internal sealed record PageImage(ComicReaderPage Page, string Url);
}
