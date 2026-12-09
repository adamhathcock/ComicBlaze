using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ComicBlaze.Components;

public interface IComicPageSource : IAsyncDisposable
{
    IReadOnlyList<ComicPageIndex> Index { get; }

    ValueTask<ComicReaderPage?> GetPageByIndex(
        int index,
        CancellationToken cancellationToken = default
    );

    ValueTask<ComicReaderPage?> GetPage(
        ComicPageIndex page,
        CancellationToken cancellationToken = default
    );
}
