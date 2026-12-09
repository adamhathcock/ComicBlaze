using System;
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
    private ElementReference _openFileDialog;
    private IJSObjectReference? _dialogModule;
    private bool _isLoading;
    private bool _isOpeningFile;
    private bool _isImporting;
    private int _importCompleted;
    private int _importTotal;
    private string? _importStage;
    private bool _showAbout;
    private bool _showPages;
    private bool _isReady;
    private string? _openedStoredComicId;

    private IComicPageSource? Reader => _navigator.Reader;

    private ComicReaderPage? CurrentPage => _navigator.CurrentPage;

    private string? ComicUrl => _objectUrls?.CurrentUrl;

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
            try
            {
                await _objectUrls.InitializeAsync();
                await StorageSettings.InitializeAsync();
            }
            catch (JSException exception)
            {
                Logger.LogError(exception, "Unable to initialize the comic reader.");
                _loadError = exception.Message;
                await InvokeAsync(StateHasChanged);
                return;
            }

            _isReady = true;
            await OpenRequestedStoredComicAsync();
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
        return LoadPage((CurrentPage?.Index ?? -1) + 1);
    }

    private Task Previous()
    {
        return CurrentPage is null ? Task.CompletedTask : LoadPage(CurrentPage.Index - 1);
    }

    private Task LoadPage(ComicPageIndex page)
    {
        return LoadPageAsync(() => _navigator.LoadAsync(page, DisplayPageAsync));
    }

    private Task LoadPage(int pageIndex)
    {
        return LoadPageAsync(() => _navigator.LoadAsync(pageIndex, DisplayPageAsync));
    }

    private async Task LoadPageAsync(Func<Task> loadPage)
    {
        try
        {
            await loadPage();
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to load comic page.");
            _loadError = $"Unable to load this page: {ex.Message}";
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ReadFile(InputFileChangeEventArgs eventArgs)
    {
        if (!_isReady || _isOpeningFile)
        {
            return;
        }

        _isOpeningFile = true;
        _loadError = null;
        _openError = null;

        IComicPageSource? reader = null;
        try
        {
            await ReleaseCurrentComicAsync();
            if (StorageSettings.StorageEnabled)
            {
                _pageInfo = "archive";
                _importStage = "Opening archive";
                _importCompleted = 0;
                _importTotal = 0;
                _isImporting = true;
                _isLoading = true;
                await InvokeAsync(StateHasChanged);
                reader = await StoredComicFileLoader.ImportAsync(
                    eventArgs.File,
                    OpfsStorage,
                    StorageSettings.LogLevel,
                    ReportImportProgressAsync
                );
                _isImporting = false;
                _isLoading = false;
            }
            else
            {
                reader = await ComicArchiveFileLoader.OpenAsync(eventArgs.File, JS);
            }

            ConfigureReader(reader);
            await _navigator.ReplaceReaderAsync(reader);
            reader = null;
            _openedStoredComicId = null;

            await Home();
            if (_dialogModule is not null)
            {
                await _dialogModule.InvokeBrowserVoidAsync("close", _openFileDialog);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to open archive {FileName}.", eventArgs.File.Name);
            _openError = "Unable to open this archive. Choose another comic archive and try again.";
        }
        finally
        {
            _isOpeningFile = false;
            _isLoading = false;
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

    private void ConfigureReader(IComicPageSource reader)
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
    }

    private async Task<bool> DisplayPageAsync(ComicReaderPage page, Func<bool> isCurrentRequest)
    {
        var objectUrls = _objectUrls
            ?? throw new InvalidOperationException("The browser image loader is not ready.");
        var displayed = await objectUrls.ReplaceAsync(
            page.Bytes,
            page.ContentType,
            isCurrentRequest
        );
        if (displayed && isCurrentRequest())
        {
            _loadError = null;
        }

        return displayed;
    }

    private async Task ReleaseCurrentComicAsync()
    {
        await _navigator.ReplaceReaderAsync(null);
        _pageInfo = null;
        _importStage = null;
        _importCompleted = 0;
        _importTotal = 0;
        _isImporting = false;
        _isLoading = false;
        if (_objectUrls is not null)
        {
            await _objectUrls.RevokeAsync();
        }
    }

    private async Task OpenRequestedStoredComicAsync()
    {
        if (string.IsNullOrWhiteSpace(StoredComicId) || StoredComicId == _openedStoredComicId)
        {
            return;
        }

        IComicPageSource? reader = null;
        try
        {
            _isLoading = true;
            _pageInfo = "stored comic";
            await InvokeAsync(StateHasChanged);
            reader = await OpfsStorage.OpenAsync(StoredComicId, StorageSettings.LogLevel);
            ConfigureReader(reader);
            await _navigator.ReplaceReaderAsync(reader);
            reader = null;
            _openedStoredComicId = StoredComicId;
            _loadError = null;
            await Home();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to open stored archive {ComicId}.", StoredComicId);
            _loadError = $"Unable to open stored archive: {ex.Message}";
            await InvokeAsync(StateHasChanged);
        }
        finally
        {
            _isLoading = false;
            if (reader is not null)
            {
                await reader.DisposeAsync();
            }
        }
    }

    private void PagesList()
    {
        _showPages = true;
    }

    private async Task Open()
    {
        _openError = null;
        try
        {
            _dialogModule ??= await JS.ImportModuleAsync("./js/open-file-dialog.js");
            await _dialogModule.InvokeBrowserVoidAsync("show", _openFileDialog);
        }
        catch (JSException ex)
        {
            Logger.LogError(ex, "Unable to open the file picker.");
            _loadError = "Unable to open the file picker.";
        }
    }

    private void About()
    {
        _showAbout = true;
    }

    private async Task PageClicked(ComicPageIndex page)
    {
        _showPages = false;
        await LoadPage(page);
    }

    private void CloseAbout()
    {
        _showAbout = false;
    }

    private void ClosePages()
    {
        _showPages = false;
    }

    public async ValueTask DisposeAsync()
    {
        await ReleaseCurrentComicAsync();
        await _navigator.DisposeAsync();
        if (_objectUrls is not null)
        {
            await _objectUrls.DisposeAsync();
        }

        if (_dialogModule is not null)
        {
            await _dialogModule.DisposeAsync();
        }
    }
}
