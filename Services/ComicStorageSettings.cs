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
    private bool _initialized;

    public ComicStorageSettings(IJSRuntime javascript)
    {
        _javascript = javascript;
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

        var storageEnabled = await _javascript.InvokeAsync<string?>("localStorage.getItem", StorageEnabledKey);
        StorageEnabled = bool.TryParse(storageEnabled, out var enabled) && enabled;

        var logLevel = await _javascript.InvokeAsync<string?>("localStorage.getItem", LogLevelKey);
        if (Enum.TryParse<LogLevel>(logLevel, ignoreCase: true, out var parsedLogLevel))
        {
            LogLevel = parsedLogLevel;
        }

        _initialized = true;
    }

    public async Task SetStorageEnabledAsync(bool enabled)
    {
        StorageEnabled = enabled;
        await _javascript.InvokeVoidAsync("localStorage.setItem", StorageEnabledKey, enabled.ToString().ToLowerInvariant());
        Changed?.Invoke();
    }

    public async Task SetLogLevelAsync(LogLevel logLevel)
    {
        LogLevel = logLevel;
        await _javascript.InvokeVoidAsync("localStorage.setItem", LogLevelKey, logLevel.ToString());
        Changed?.Invoke();
    }
}
