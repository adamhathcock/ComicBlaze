using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ComicBlaze.Components;

public sealed record StoredComicInfo(
    string Id,
    string Name,
    long ArchiveBytes,
    string StoredAt,
    IReadOnlyList<ComicPageIndex> Pages,
    int ExtractedPageCount,
    IReadOnlyList<int>? PageFileIndexes = null,
    ComicMetadata? Metadata = null
)
{
    [JsonIgnore]
    public bool IsLikelyStandaloneCover => ExtractedPageCount == 1;

    [JsonIgnore]
    public int? Bookmark { get; init; }

    [JsonIgnore]
    public string ReadLabel => Bookmark is > 0 ? "Resume" : "Read";

    [JsonIgnore]
    public ComicMetadata? OriginalMetadata { get; init; }

    [JsonIgnore]
    public string DisplayName => Metadata?.DisplayName(Name) ?? Name;
}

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
