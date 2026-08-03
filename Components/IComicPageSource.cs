using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComicBlaze.Components;

public interface IComicPageSource : IAsyncDisposable
{
    Func<string, Task>? LoadingPage { get; set; }

    Func<string, Task>? LoadedPage { get; set; }

    IReadOnlyList<ComicPageIndex> Index { get; }

    ValueTask<ComicReaderPage?> GetPageByIndex(int index, CancellationToken cancellationToken = default);

    ValueTask<ComicReaderPage?> GetPage(ComicPageIndex page, CancellationToken cancellationToken = default);
}
