using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public enum LibrarySort
{
    Newest,
    Oldest,
    NameAscending,
    NameDescending
}

public sealed class ComicStorageSettings
{
    private const string LogLevelKey = "comic-blaze.log-level";
    private const string SortKey = "comic-blaze.library-sort";
    private readonly IJSRuntime _javascript;
    private readonly ILogger<ComicStorageSettings> _logger;
    private bool _initialized;

    public ComicStorageSettings(IJSRuntime javascript, ILogger<ComicStorageSettings> logger)
    {
        _javascript = javascript;
        _logger = logger;
    }

    public LogLevel LogLevel { get; private set; } = LogLevel.Warning;
    public LibrarySort SortOrder { get; private set; } = LibrarySort.Newest;

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        try
        {
            var logLevel = await _javascript.InvokeAsync<string?>(
                "localStorage.getItem",
                LogLevelKey
            );
            if (Enum.TryParse<LogLevel>(logLevel, ignoreCase: true, out var parsedLogLevel))
            {
                LogLevel = parsedLogLevel;
            }

            var sort = await _javascript.InvokeAsync<string?>("localStorage.getItem", SortKey);
            if (Enum.TryParse<LibrarySort>(sort, out var order) && Enum.IsDefined(order))
            {
                SortOrder = order;
            }
        }
        catch (JSException exception)
        {
            _logger.LogWarning(exception, "Unable to load browser settings. Using defaults.");
        }

        _initialized = true;
    }

    public async Task SetLogLevelAsync(LogLevel logLevel)
    {
        await SaveAsync(LogLevelKey, logLevel.ToString());
        LogLevel = logLevel;
    }

    public async Task SetSortOrderAsync(LibrarySort order)
    {
        SortOrder = order;
        try
        {
            await SaveAsync(SortKey, order.ToString());
        }
        catch (JSException exception)
        {
            _logger.LogWarning(exception, "Unable to remember library sort order.");
        }
    }

    private async ValueTask SaveAsync(string key, string value)
    {
        try
        {
            await _javascript.InvokeVoidAsync("localStorage.setItem", key, value);
        }
        catch (JSException exception)
        {
            throw new JSException(
                $"Unable to save browser settings: {exception.Message}",
                exception
            );
        }
    }
}
