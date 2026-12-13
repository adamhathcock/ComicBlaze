using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ComicBlaze.Components;
using ComicBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Pages;

public partial class Index : IAsyncDisposable
{
    private readonly ComicPageNavigator _navigator = new();
    private string? _loadError;
    private BrowserObjectUrlManager? _objectUrls;
    private ComicReadingProgress? _readingProgress;
    private ElementReference _readerElement;
    private ElementReference _pagesDialog;
    private IJSObjectReference? _readerUi;
    private IJSObjectReference? _readerListeners;
    private DotNetObjectReference<Index>? _readerReference;
    private Task? _initialization;
    private bool _showControls = true;
    private bool _focusReader;
    private bool _fitWidth;
    private bool _keepZoom;
    private bool _twoPages;
    private string? _renderedComicUrl;
    private bool _isLoading;
    private bool _isReady;
    private long _comicOpenRequest;
    private bool _disposed;

    private IComicPageSource? Reader => _navigator.Reader;

    private ComicReaderPage? CurrentPage => _navigator.CurrentPage;

    private string? ComicUrl => _objectUrls?.Current?.Url;

    private ComicPageSpread CurrentSpread =>
        ComicPageSpread.ForPage(CurrentPage!.Index, Reader!.Index.Count, _twoPages);

    private string PageLabel
    {
        get
        {
            var index = CurrentPage!.Index;
            var count = Reader!.Index.Count;
            return _twoPages && _navigator.FacingPage is { } facing
                ? $"Pages {Math.Min(index, facing.Index) + 1}–{Math.Max(index, facing.Index) + 1} of {count}"
                : $"Page {index + 1} of {count}";
        }
    }

    private IReadOnlyList<BrowserObjectUrlManager.PageImage> VisiblePages
    {
        get
        {
            if (_objectUrls?.Current is not { } page)
            {
                return [];
            }

            if (!_twoPages || _objectUrls.Facing is not { } facing)
            {
                return [page];
            }

            return page.Page.Index < facing.Page.Index ? [page, facing] : [facing, page];
        }
    }

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private ComicStorageSettings StorageSettings { get; set; } = default!;

    [Inject]
    private ComicOpfsStorage OpfsStorage { get; set; } = default!;

    [Inject]
    private ILogger<Index> Logger { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "comic")]
    public string? StoredComicId { get; set; }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _initialization = InitializeReaderAsync();
            await _initialization;
            if (_disposed)
            {
                return;
            }
            if (_isReady)
            {
                await OpenRequestedStoredComicAsync();
            }
            else
            {
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (_disposed)
        {
            return;
        }
        if (_focusReader && _readerUi is not null)
        {
            _focusReader = false;
            await _readerUi.InvokeBrowserVoidAsync("focusReader", _readerElement);
        }

        if (_renderedComicUrl != ComicUrl && _readerListeners is not null)
        {
            _renderedComicUrl = ComicUrl;
            await _readerListeners.InvokeBrowserVoidAsync("resetPage", _keepZoom && ComicUrl is not null);
        }
    }

    private async Task InitializeReaderAsync()
    {
        _objectUrls = new BrowserObjectUrlManager(JS);
        _readingProgress = new ComicReadingProgress(JS, Logger);
        try
        {
            await _objectUrls.InitializeAsync();
            await StorageSettings.InitializeAsync();
            _readerUi = await JS.ImportModuleAsync("./js/reader-ui.js");
            _readerReference = DotNetObjectReference.Create(this);
            _readerListeners = await _readerUi.InvokeBrowserAsync<IJSObjectReference>(
                "attach",
                _readerElement,
                _readerReference
            );
            ConfigureNavigator();
            _isReady = true;
        }
        catch (JSException exception)
        {
            Logger.LogError(exception, "Unable to initialize the comic reader.");
            _loadError = exception.Message;
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_isReady)
        {
            await OpenRequestedStoredComicAsync();
        }
    }

    private Task Home()
    {
        return LoadPage(0);
    }

    private Task Next()
    {
        return CurrentPage is null ? Task.CompletedTask : LoadPage(CurrentSpread.NextIndex);
    }

    private Task Previous()
    {
        return CurrentPage is null
            ? Task.CompletedTask
            : LoadPage(CurrentSpread.PreviousIndex(_twoPages));
    }

    private async Task LoadPage(int pageIndex)
    {
        try
        {
            await _navigator.LoadAsync(pageIndex, _twoPages, DisplayPagesAsync);
        }
        catch (Exception ex)
        {
            if (_disposed)
            {
                return;
            }
            Logger.LogError(ex, "Unable to load comic page.");
            _loadError = $"Unable to load this page: {ex.Message}";
        }
        await InvokeAsync(StateHasChanged);
    }

    private void ConfigureNavigator()
    {
        _navigator.PageDisplayed = (reader, page) =>
            reader is OpfsComicReader stored
                ? _readingProgress!.SaveAsync(stored.Manifest.Id, page.Index)
                : Task.CompletedTask;
    }

    private async Task<bool> DisplayPagesAsync(
        ComicReaderPage page,
        ComicReaderPage? facing,
        Func<bool> isCurrentRequest
    )
    {
        var objectUrls = _objectUrls
            ?? throw new InvalidOperationException("The browser image loader is not ready.");
        var displayed = await objectUrls.ReplaceAsync(page, facing, isCurrentRequest);
        if (displayed && isCurrentRequest())
        {
            _loadError = null;
        }

        return displayed;
    }

    private async Task ReplaceCurrentComicAsync(IComicPageSource? reader)
    {
        var replacement = _navigator.ReplaceReaderAsync(reader);
        _objectUrls?.Clear();
        await replacement;
    }

    private bool IsCurrentOpen(long request) => !_disposed && request == _comicOpenRequest;

    private async Task OpenRequestedStoredComicAsync()
    {
        var comicId = StoredComicId;
        if (
            comicId is not null
            && Reader is OpfsComicReader active
            && active.Manifest.Id == comicId
        )
        {
            return;
        }

        var request = ++_comicOpenRequest;
        OpfsComicReader? reader = null;
        try
        {
            _loadError = null;
            _showControls = true;
            await ReplaceCurrentComicAsync(null);
            if (!IsCurrentOpen(request) || string.IsNullOrWhiteSpace(comicId))
            {
                return;
            }

            _isLoading = true;
            await InvokeAsync(StateHasChanged);
            reader = await OpfsStorage.OpenAsync(comicId, StorageSettings.LogLevel);
            var bookmark = await _readingProgress!.GetPageIndexAsync(comicId, reader.Index.Count);
            if (!IsCurrentOpen(request))
            {
                return;
            }

            var replacement = ReplaceCurrentComicAsync(reader);
            reader = null;
            await replacement;
            if (!IsCurrentOpen(request))
            {
                return;
            }

            await LoadPage(bookmark);
            if (bookmark != 0 && CurrentPage is null && IsCurrentOpen(request))
            {
                await Home();
            }

            if (!IsCurrentOpen(request))
            {
                return;
            }

            if (CurrentPage is not null)
            {
                _focusReader = true;
            }
            else
            {
                _loadError ??= "The archive has no readable pages.";
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentOpen(request))
            {
                Logger.LogError(ex, "Unable to open stored archive {ComicId}.", comicId);
                _loadError = $"Unable to open stored archive: {ex.Message}";
            }
        }
        finally
        {
            if (IsCurrentOpen(request))
            {
                _isLoading = false;
                await InvokeAsync(StateHasChanged);
            }
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }
        }
    }

    private Task PagesList()
    {
        return ShowDialogAsync(_pagesDialog);
    }

    private async Task ShowDialogAsync(ElementReference dialog)
    {
        try
        {
            if (_readerUi is not null)
            {
                await _readerUi.InvokeBrowserVoidAsync("showDialog", dialog);
            }
        }
        catch (JSException ex)
        {
            Logger.LogError(ex, "Unable to open reader dialog.");
            _loadError = "Unable to open this dialog.";
        }
    }

    private async Task PageClicked(int page)
    {
        await _readerUi!.InvokeBrowserVoidAsync("closeDialog", _pagesDialog);
        await LoadPage(page);
    }

    private async Task SetFitAsync(bool fitWidth)
    {
        _fitWidth = fitWidth;
        await _readerListeners!.InvokeBrowserVoidAsync("resetPage");
    }

    private Task ShowSinglePage() => SetPageLayoutAsync(twoPages: false);

    private Task ShowTwoPages() => SetPageLayoutAsync(twoPages: true);

    private Task SetPageLayoutAsync(bool twoPages)
    {
        if (_twoPages == twoPages || CurrentPage is not { } page)
        {
            return Task.CompletedTask;
        }

        _twoPages = twoPages;
        return LoadPage(page.Index);
    }

    [JSInvokable]
    public Task HandleReaderSwipe(double dx, double dy, double elapsedMs)
    {
        var distance = Math.Abs(dx);
        if (elapsedMs >= 800 || distance < 45 || distance <= 1.5 * Math.Abs(dy))
        {
            return Task.CompletedTask;
        }

        return dx < 0 ? Next() : Previous();
    }

    [JSInvokable]
    public Task HandleReaderTap(double? touchPosition)
    {
        // Mouse and pen clicks toggle the controls anywhere on the page.
        return touchPosition switch
        {
            < 0.3 => Previous(),
            > 0.7 => Next(),
            _ => ToggleViewerControls(),
        };
    }

    private Task ToggleViewerControls()
    {
        _showControls = !_showControls;
        _focusReader = !_showControls;
        return InvokeAsync(StateHasChanged);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_initialization is not null)
        {
            await _initialization;
        }
        await ReplaceCurrentComicAsync(null);
        await _navigator.DisposeAsync();
        if (_objectUrls is not null)
        {
            await _objectUrls.DisposeAsync();
        }

        if (_readerListeners is not null)
        {
            await _readerListeners.InvokeBrowserVoidAsync("detach");
            await _readerListeners.DisposeAsync();
        }

        if (_readerUi is not null)
        {
            await _readerUi.DisposeAsync();
        }

        _readerReference?.Dispose();
    }
}
