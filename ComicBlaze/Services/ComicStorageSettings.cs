using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public sealed class ComicStorageSettings
{
    private const string StorageEnabledKey = "comic-blaze.storage-enabled";
    private const string LogLevelKey = "comic-blaze.log-level";
    private readonly IJSRuntime _javascript;
    private readonly ILogger<ComicStorageSettings> _logger;
    private bool _initialized;

    public ComicStorageSettings(IJSRuntime javascript, ILogger<ComicStorageSettings> logger)
    {
        _javascript = javascript;
        _logger = logger;
    }

    public bool StorageEnabled { get; private set; }

    public LogLevel LogLevel { get; private set; } = LogLevel.Warning;

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        try
        {
            var storageEnabled = await _javascript.InvokeAsync<string?>(
                "localStorage.getItem",
                StorageEnabledKey
            );
            var logLevel = await _javascript.InvokeAsync<string?>(
                "localStorage.getItem",
                LogLevelKey
            );
            StorageEnabled = bool.TryParse(storageEnabled, out var enabled) && enabled;
            if (Enum.TryParse<LogLevel>(logLevel, ignoreCase: true, out var parsedLogLevel))
            {
                LogLevel = parsedLogLevel;
            }
        }
        catch (JSException exception)
        {
            _logger.LogWarning(exception, "Unable to load browser settings. Using defaults.");
        }

        _initialized = true;
    }

    public async Task SetStorageEnabledAsync(bool enabled)
    {
        await SaveAsync(StorageEnabledKey, enabled.ToString().ToLowerInvariant());
        StorageEnabled = enabled;
        Changed?.Invoke();
    }

    public async Task SetLogLevelAsync(LogLevel logLevel)
    {
        await SaveAsync(LogLevelKey, logLevel.ToString());
        LogLevel = logLevel;
        Changed?.Invoke();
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
