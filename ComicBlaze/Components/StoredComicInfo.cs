using System.Collections.Generic;

namespace ComicBlaze.Components;

public sealed record StoredComicInfo(
    string Id,
    string Name,
    long ArchiveBytes,
    string StoredAt,
    IReadOnlyList<ComicPageIndex> Pages,
    int ExtractedPageCount,
    IReadOnlyList<int>? PageFileIndexes = null
);

public sealed record ComicImportProgress(
    string Stage,
    string? PageName,
    int CompletedPages,
    int TotalPages
);

public sealed record ComicStorageDiagnostics(
    bool IsSupported,
    bool IsPersistent,
    long UsageBytes,
    long QuotaBytes
);
