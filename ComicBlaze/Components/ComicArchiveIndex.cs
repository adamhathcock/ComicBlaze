using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace ComicBlaze.Components;

internal sealed class ComicArchiveIndex
{
    private static readonly IReadOnlyDictionary<string, string> ImageContentTypes = new Dictionary<
        string,
        string
    >(StringComparer.OrdinalIgnoreCase)
    {
        [".avif"] = "image/avif",
        [".bmp"] = "image/bmp",
        [".gif"] = "image/gif",
        [".jpe"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".jfif"] = "image/jpeg",
        [".jpg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
    };

    private readonly Dictionary<string, PageSlot> _pagesByName;

    private ComicArchiveIndex(ComicPageIndex[] pages, Dictionary<string, PageSlot> pagesByName)
    {
        Pages = pages;
        _pagesByName = pagesByName;
    }

    public IReadOnlyList<ComicPageIndex> Pages { get; }

    public static async Task<ComicArchiveIndex> CreateAsync(
        IAsyncArchive archive,
        CancellationToken cancellationToken
    )
    {
        var slots = new List<PageSlot>();
        var entriesByName = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);
        await foreach (var entry in archive.EntriesAsync.WithCancellation(cancellationToken))
        {
            if (TryCreatePage(entry, out var page) && entriesByName.TryAdd(page.Name, entry))
            {
                slots.Add(new PageSlot(page, entry, 0));
            }
        }

        slots.Sort(
            static (left, right) =>
                NaturalStringComparer.Instance.Compare(left.Page.Name, right.Page.Name)
        );
        var pages = new ComicPageIndex[slots.Count];
        var pagesByName = new Dictionary<string, PageSlot>(slots.Count, StringComparer.Ordinal);
        for (var index = 0; index < slots.Count; index++)
        {
            var slot = slots[index] with { Position = index };
            slots[index] = slot;
            pages[index] = slot.Page;
            pagesByName.Add(slot.Page.Name, slot);
        }

        return new ComicArchiveIndex(pages, pagesByName);
    }

    public bool TryGet(
        string name,
        out IArchiveEntry entry,
        out ComicPageIndex page,
        out int position
    )
    {
        if (_pagesByName.TryGetValue(name, out var slot))
        {
            entry = slot.Entry;
            page = slot.Page;
            position = slot.Position;
            return true;
        }

        entry = default!;
        page = default!;
        position = default;
        return false;
    }

    public static bool TryCreatePage(IEntry entry, out ComicPageIndex page)
    {
        var name = entry.Key;
        if (
            name is not null
            && !entry.IsDirectory
            && ImageContentTypes.TryGetValue(Path.GetExtension(name), out var contentType)
        )
        {
            page = new ComicPageIndex(name, contentType);
            return true;
        }

        page = default!;
        return false;
    }

    private sealed record PageSlot(ComicPageIndex Page, IArchiveEntry Entry, int Position);
}

internal sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? left, string? right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        if (left is null)
        {
            return -1;
        }

        if (right is null)
        {
            return 1;
        }

        var leftIndex = 0;
        var rightIndex = 0;
        while (leftIndex < left.Length && rightIndex < right.Length)
        {
            if (char.IsDigit(left[leftIndex]) && char.IsDigit(right[rightIndex]))
            {
                var numberComparison = CompareNumbers(left, ref leftIndex, right, ref rightIndex);
                if (numberComparison != 0)
                {
                    return numberComparison;
                }

                continue;
            }

            var characterComparison = char.ToUpperInvariant(left[leftIndex])
                .CompareTo(char.ToUpperInvariant(right[rightIndex]));
            if (characterComparison != 0)
            {
                return characterComparison;
            }

            leftIndex++;
            rightIndex++;
        }

        var lengthComparison = left.Length.CompareTo(right.Length);
        return lengthComparison != 0
            ? lengthComparison
            : StringComparer.Ordinal.Compare(left, right);
    }

    private static int CompareNumbers(
        string left,
        ref int leftIndex,
        string right,
        ref int rightIndex
    )
    {
        var leftStart = leftIndex;
        var rightStart = rightIndex;
        while (leftIndex < left.Length && char.IsDigit(left[leftIndex]))
        {
            leftIndex++;
        }

        while (rightIndex < right.Length && char.IsDigit(right[rightIndex]))
        {
            rightIndex++;
        }

        var leftSignificantStart = SkipLeadingZeroes(left, leftStart, leftIndex);
        var rightSignificantStart = SkipLeadingZeroes(right, rightStart, rightIndex);
        var leftSignificantLength = leftIndex - leftSignificantStart;
        var rightSignificantLength = rightIndex - rightSignificantStart;
        var lengthComparison = leftSignificantLength.CompareTo(rightSignificantLength);
        if (lengthComparison != 0)
        {
            return lengthComparison;
        }

        for (var index = 0; index < leftSignificantLength; index++)
        {
            var digitComparison = left[leftSignificantStart + index]
                .CompareTo(right[rightSignificantStart + index]);
            if (digitComparison != 0)
            {
                return digitComparison;
            }
        }

        return (leftIndex - leftStart).CompareTo(rightIndex - rightStart);
    }

    private static int SkipLeadingZeroes(string value, int start, int end)
    {
        while (start < end - 1 && value[start] == '0')
        {
            start++;
        }

        return start;
    }
}
