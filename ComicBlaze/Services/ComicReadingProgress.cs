using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

internal sealed class ComicReadingProgress(IJSRuntime javascript, ILogger logger)
{
    public async ValueTask<int> GetPageIndexAsync(string comicId, int pageCount)
    {
        try
        {
            var bookmark = await javascript.InvokeAsync<string?>(
                "localStorage.getItem",
                Key(comicId)
            );
            if (
                int.TryParse(
                    bookmark,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var index
                )
                && index < pageCount
            )
            {
                return index;
            }
        }
        catch (JSException exception)
        {
            logger.LogWarning(exception, "Unable to read the bookmark for {ComicId}.", comicId);
        }

        return 0;
    }

    public async Task SaveAsync(string comicId, int pageIndex)
    {
        try
        {
            await javascript.InvokeVoidAsync(
                "localStorage.setItem",
                Key(comicId),
                pageIndex.ToString(CultureInfo.InvariantCulture)
            );
        }
        catch (JSException exception)
        {
            logger.LogWarning(exception, "Unable to save the bookmark for {ComicId}.", comicId);
        }
    }

    private static string Key(string comicId) => $"comic-blaze.bookmark:{comicId}";
}
