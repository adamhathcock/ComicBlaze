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
    private ElementReference _readerElement;
    private ElementReference _menuTrigger;
    private ElementReference _pagesDialog;
    private IJSObjectReference? _readerUi;
    private IJSObjectReference? _readerListeners;
    private DotNetObjectReference<Index>? _readerReference;
    private Task? _initialization;
    private bool _showControls = true;
    private bool _focusReader;
    private bool _menuOpen;
    private bool _fullscreenSupported;
    private readonly ReaderZoom _zoom = new();
    private ReaderGesture? _gesture;
    private PendingTap? _pendingTap;

    private sealed record PendingTap(ReaderGesture Gesture, ReaderAction Action);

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
    private ComicReadingProgress ReadingProgress { get; set; } = default!;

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
        if (_focusReader)
        {
            _focusReader = false;
            await _readerElement.FocusAsync(preventScroll: true);
        }

        if (_renderedComicUrl != ComicUrl && _readerListeners is not null)
        {
            _renderedComicUrl = ComicUrl;
            await ResetPageAsync(_keepZoom && ComicUrl is not null);
        }
    }

    private async Task InitializeReaderAsync()
    {
        _objectUrls = new BrowserObjectUrlManager(JS);
        try
        {
            await StorageSettings.InitializeAsync();
            _readerUi = await JS.ImportModuleAsync("./js/reader-ui.js");
            _readerReference = DotNetObjectReference.Create(this);
            _readerListeners = await _readerUi.InvokeBrowserAsync<IJSObjectReference>(
                "attach",
                _readerElement,
                _readerReference
            );
            _fullscreenSupported = await _readerListeners.GetValueAsync<bool>(
                "fullscreenSupported"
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
                ? ReadingProgress.SaveAsync(stored.Manifest.Id, page.Index)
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
            var bookmark = reader.Manifest.Bookmark ?? 0;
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

    private async Task ToggleMenu()
    {
        if (_menuOpen)
        {
            await CloseMenu();
        }
        else
        {
            _menuOpen = true;
        }
    }

    private ValueTask CloseMenu()
    {
        _menuOpen = false;
        return _menuTrigger.FocusAsync(preventScroll: true);
    }

    private async Task ToggleFullscreen()
    {
        try
        {
            await _readerUi!.InvokeBrowserVoidAsync("toggleFullscreen", _readerElement);
        }
        catch (JSException ex)
        {
            Logger.LogWarning(ex, "Unable to toggle fullscreen.");
        }
        await CloseMenu();
    }

    private async Task FirstPage()
    {
        await CloseMenu();
        await Home();
    }

    private async Task ToggleKeepZoom()
    {
        _keepZoom = !_keepZoom;
        await CloseMenu();
    }

    private async Task SetFitAsync(bool fitWidth)
    {
        _fitWidth = fitWidth;
        await CloseMenu();
        await ResetPageAsync(keepZoom: false);
    }

    private ValueTask ResetPageAsync(bool keepZoom)
    {
        CancelGesture();
        _zoom.Reset(keepZoom);
        return _readerListeners!.InvokeBrowserVoidAsync("resetPage", _zoom.Scale);
    }

    private async Task SetPageLayoutAsync(bool twoPages)
    {
        await CloseMenu();
        if (_twoPages == twoPages || CurrentPage is not { } page)
        {
            return;
        }

        _twoPages = twoPages;
        await LoadPage(page.Index);
    }

    private void HideControls()
    {
        _menuOpen = false;
        _showControls = false;
        _focusReader = true;
    }

    [JSInvokable]
    public void CancelGesture()
    {
        _gesture = null;
        _pendingTap = null;
    }

    [JSInvokable]
    public bool StartGesture(
        bool onPage,
        double x,
        double y,
        double timestamp,
        bool touch,
        bool canPan
    )
    {
        if (_menuOpen)
        {
            CancelGesture();
            _menuOpen = false;
            StateHasChanged();
            return false;
        }

        if (!onPage || _disposed)
        {
            CancelGesture();
            return false;
        }

        _gesture = new ReaderGesture(x, y, timestamp, touch, canSwipe: _zoom.Scale == 1 && !canPan);
        return true;
    }

    [JSInvokable]
    public void MoveGesture(double x, double y) => _gesture?.Move(x, y);

    [JSInvokable]
    public void MarkPan() => _gesture?.MarkMoved();

    [JSInvokable]
    public async Task FinishGesture(double x, double y, double timestamp, double left, double width)
    {
        var gesture = _gesture;
        _gesture = null;
        if (gesture is null)
        {
            return;
        }

        var action = gesture.Finish(x, y, timestamp, left, width);
        if (action == ReaderAction.None || !gesture.IsTouchTap)
        {
            await ApplyActionAsync(action);
            return;
        }

        var previous = _pendingTap;
        _pendingTap = null;
        if (previous is not null && gesture.Near(previous.Gesture))
        {
            await _readerListeners!.InvokeBrowserVoidAsync(
                "applyZoom",
                _zoom.DoubleTap(gesture.X, gesture.Y)
            );
            return;
        }

        // A second nearby tap zooms instead of following the first tap's page action.
        var tap = _pendingTap = new PendingTap(gesture, action);
        if (previous is not null)
        {
            await ApplyActionAsync(previous.Action);
        }
        await Task.Delay(280);
        if (ReferenceEquals(_pendingTap, tap))
        {
            _pendingTap = null;
            await ApplyActionAsync(action);
        }
    }

    [JSInvokable]
    public void StartPair(double x1, double y1, double x2, double y2, double timestamp)
    {
        CancelGesture();
        _zoom.Start(x1, y1, x2, y2, timestamp);
    }

    [JSInvokable]
    public ZoomChange? MovePair(double x1, double y1, double x2, double y2) =>
        _zoom.Move(x1, y1, x2, y2);

    [JSInvokable]
    public Task FinishPair(double timestamp) => ApplyActionAsync(_zoom.Finish(timestamp));

    private Task ApplyActionAsync(ReaderAction action)
    {
        switch (action)
        {
            case ReaderAction.Next:
                return Next();
            case ReaderAction.Previous:
                return Previous();
            case ReaderAction.ToggleControls:
                _showControls = !_showControls;
                _focusReader = !_showControls;
                return InvokeAsync(StateHasChanged);
            default:
                return Task.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        CancelGesture();
        if (_initialization is not null)
        {
            await _initialization;
        }
        await ReplaceCurrentComicAsync(null);
        await _navigator.DisposeAsync();
        _objectUrls?.Dispose();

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
