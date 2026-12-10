using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ComicBlaze.Components;
using ComicBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Pages;

public partial class Index : IAsyncDisposable
{
    private const string ArchiveFileTypes =
        ".cb7,.cbr,.cbt,.cbz,.7z,.rar,.tar,.zip,.gz,.bz2,.xz,.lz,.zst";

    private readonly ComicPageNavigator _navigator = new();
    private string? _pageInfo;
    private string? _loadError;
    private string? _openError;
    private BrowserObjectUrlManager? _objectUrls;
    private ComicReadingProgress? _readingProgress;
    private ElementReference _readerElement;
    private ElementReference _pageViewport;
    private ElementReference _openFileDialog;
    private ElementReference _pagesDialog;
    private ElementReference _aboutDialog;
    private IJSObjectReference? _readerUi;
    private IJSObjectReference? _readerListeners;
    private DotNetObjectReference<Index>? _readerReference;
    private bool _viewerMode;
    private bool _showControls;
    private bool _focusReader;
    private bool _fitWidth;
    private bool _twoPages;
    private string? _renderedComicUrl;
    private bool _isLoading;
    private bool _isOpeningFile;
    private OpeningMode _openingMode;
    private IBrowserFile? _directReadFile;
    private bool _isImporting;
    private int _importCompleted;
    private int _importTotal;
    private string? _importStage;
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

    private double ImportProgressPercent =>
        _importTotal == 0 ? 0 : 100d * _importCompleted / _importTotal;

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
            }
            catch (JSException exception)
            {
                Logger.LogError(exception, "Unable to initialize the comic reader.");
                _loadError = exception.Message;
                await InvokeAsync(StateHasChanged);
                return;
            }

            _isReady = true;
            ConfigureNavigator();
            await OpenRequestedStoredComicAsync();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (_focusReader && _readerUi is not null)
        {
            _focusReader = false;
            await _readerUi.InvokeBrowserVoidAsync("focusReader", _readerElement, _viewerMode);
        }

        if (_renderedComicUrl != ComicUrl && _readerUi is not null)
        {
            _renderedComicUrl = ComicUrl;
            await _readerUi.InvokeBrowserVoidAsync("resetPageScroll", _pageViewport);
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_isReady)
        {
            await OpenRequestedStoredComicAsync();
        }
    }

    public Task Home()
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
            Logger.LogError(ex, "Unable to load comic page.");
            _loadError = $"Unable to load this page: {ex.Message}";
        }
        await InvokeAsync(StateHasChanged);
    }

    private Task ReadFile(InputFileChangeEventArgs eventArgs)
    {
        return OpenFileAsync(eventArgs.File, _openingMode == OpeningMode.ImportToLibrary);
    }

    private Task RetryDirectReading()
    {
        return _directReadFile is { } file
            ? OpenFileAsync(file, import: false)
            : Task.CompletedTask;
    }

    private async Task OpenFileAsync(IBrowserFile file, bool import)
    {
        if (!_isReady || _isOpeningFile)
        {
            return;
        }

        _isOpeningFile = true;
        var request = ++_comicOpenRequest;
        ClearOpenFile();

        IComicPageSource? reader = null;
        try
        {
            if (import)
            {
                _pageInfo = "archive";
                _importStage = "Opening archive";
                _importCompleted = 0;
                _importTotal = 0;
                _isImporting = true;
                _isLoading = true;
                await InvokeAsync(StateHasChanged);
                reader = await StoredComicFileLoader.ImportAsync(
                    file,
                    OpfsStorage,
                    StorageSettings.LogLevel,
                    progress =>
                        IsCurrentOpen(request)
                            ? ReportImportProgressAsync(progress)
                            : Task.CompletedTask
                );
            }
            else
            {
                reader = await ComicArchiveFileLoader.OpenAsync(file, JS);
            }

            if (!IsCurrentOpen(request))
            {
                return;
            }

            _isImporting = false;
            _loadError = null;
            var replacement = ReplaceCurrentComicAsync(reader);
            reader = null;
            await replacement;
            if (!IsCurrentOpen(request))
            {
                return;
            }

            await Home();
            if (!IsCurrentOpen(request))
            {
                return;
            }

            if (CurrentPage is null)
            {
                if (Reader is OpfsComicReader imported)
                {
                    await OpfsStorage.DeleteAsync(imported.Manifest.Id);
                    if (IsCurrentOpen(request))
                    {
                        await ReplaceCurrentComicAsync(null);
                    }
                }

                throw new InvalidOperationException(
                    _loadError ?? "The archive has no readable pages."
                );
            }

            await _readerUi!.InvokeBrowserVoidAsync("closeDialog", _openFileDialog);
            EnterViewer();
        }
        catch (ComicLibraryStorageException ex)
        {
            if (IsCurrentOpen(request))
            {
                Logger.LogWarning(ex, "Unable to import {FileName} to the library.", file.Name);
                _openError = ex.IsQuotaExceeded
                    ? "There isn't enough browser storage to import this comic."
                    : "The browser's library storage is unavailable.";
                if (ComicArchiveOptions.CanTryDirectReading(file.Name))
                {
                    _directReadFile = file;
                }
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentOpen(request))
            {
                Logger.LogError(ex, "Unable to open archive {FileName}.", file.Name);
                _openError =
                    "Unable to open this archive. Choose another comic archive and try again.";
            }
        }
        finally
        {
            _isOpeningFile = false;
            if (IsCurrentOpen(request))
            {
                _isLoading = false;
            }
            _isImporting = false;
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }
        }
    }

    private async Task ReportImportProgressAsync(ComicImportProgress progress)
    {
        _importStage = progress.Stage;
        _pageInfo = progress.PageName ?? "archive";
        _importCompleted = progress.CompletedPages;
        _importTotal = progress.TotalPages;
        _isImporting = true;
        _isLoading = true;
        await InvokeAsync(StateHasChanged);
    }

    private void ConfigureNavigator()
    {
        _navigator.LoadingPage = async pageName =>
        {
            _pageInfo = pageName;
            _isLoading = true;
            await InvokeAsync(StateHasChanged);
        };
        _navigator.LoadedPage = async _ =>
        {
            _isLoading = false;
            await InvokeAsync(StateHasChanged);
        };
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
        _viewerMode = false;
        var replacement = _navigator.ReplaceReaderAsync(reader);
        _objectUrls?.Clear();
        await replacement;
    }

    private bool IsCurrentOpen(long request) => !_disposed && request == _comicOpenRequest;

    private async Task OpenRequestedStoredComicAsync()
    {
        var comicId = StoredComicId;
        if (string.IsNullOrWhiteSpace(comicId))
        {
            return;
        }

        var request = ++_comicOpenRequest;
        if (Reader is OpfsComicReader active && active.Manifest.Id == comicId)
        {
            _isLoading = false;
            return;
        }

        OpfsComicReader? reader = null;
        try
        {
            _isLoading = true;
            _pageInfo = "stored comic";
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

            _loadError = null;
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
                EnterViewer();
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

    private async Task Open()
    {
        ClearOpenFile();
        _openingMode = StorageSettings.StorageEnabled
            ? OpeningMode.ImportToLibrary
            : OpeningMode.ReadDirectly;
        await ShowDialogAsync(_openFileDialog, resetForm: true);
    }

    private void ClearOpenFile()
    {
        _openError = null;
        _directReadFile = null;
    }

    private async Task ShowDialogAsync(ElementReference dialog, bool resetForm = false)
    {
        try
        {
            if (_readerUi is not null)
            {
                await _readerUi.InvokeBrowserVoidAsync("showDialog", dialog, resetForm);
            }
        }
        catch (JSException ex)
        {
            Logger.LogError(ex, "Unable to open reader dialog.");
            _loadError = "Unable to open this dialog.";
        }
    }

    private Task About()
    {
        return ShowDialogAsync(_aboutDialog);
    }

    private async Task PageClicked(int page)
    {
        await _readerUi!.InvokeBrowserVoidAsync("closeDialog", _pagesDialog);
        await LoadPage(page);
    }

    private void EnterViewer()
    {
        _viewerMode = true;
        _showControls = true;
        _focusReader = true;
    }

    private void ExitViewer()
    {
        _viewerMode = false;
        _focusReader = true;
    }

    private void FitPage() => _fitWidth = false;

    private void FitWidth() => _fitWidth = true;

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
    public Task ToggleViewerControls()
    {
        if (_viewerMode)
        {
            _showControls = !_showControls;
        }

        return InvokeAsync(StateHasChanged);
    }

    private enum OpeningMode
    {
        ReadDirectly,
        ImportToLibrary,
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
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
