using System;
using System.Collections.Generic;
using System.IO;
using SharpCompress.Archives;

namespace ComicBlaze.Components;

internal sealed class ComicArchiveIndex
{
    private static readonly IReadOnlyDictionary<string, string> ImageContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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

    private readonly Dictionary<string, IArchiveEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);

    private readonly List<ComicPageIndex> _pages = new();

    public IReadOnlyList<ComicPageIndex> Pages => _pages;

    public ComicArchiveIndex(IArchive archive)
    {
        foreach (var entry in archive.Entries)
        {
            var name = entry.Key;
            if (name is null || entry.IsDirectory || !TryGetImageContentType(name, out var contentType))
            {
                continue;
            }

            if (_entries.TryAdd(name, entry))
            {
                _pages.Add(new ComicPageIndex(name, contentType));
            }
        }

        _pages.Sort(static (left, right) => NaturalStringComparer.Instance.Compare(left.Name, right.Name));
        for (var index = 0; index < _pages.Count; index++)
        {
            _positions.Add(_pages[index].Name, index);
        }
    }

    public bool TryGet(string name, out IArchiveEntry entry, out ComicPageIndex page, out int position)
    {
        if (_entries.TryGetValue(name, out var archiveEntry) && _positions.TryGetValue(name, out position))
        {
            entry = archiveEntry;
            page = _pages[position];
            return true;
        }

        entry = default!;
        page = default!;
        position = default;
        return false;
    }

    private static bool TryGetImageContentType(string name, out string contentType)
    {
        return ImageContentTypes.TryGetValue(Path.GetExtension(name), out contentType!);
    }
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

            var characterComparison = char.ToUpperInvariant(left[leftIndex]).CompareTo(char.ToUpperInvariant(right[rightIndex]));
            if (characterComparison != 0)
            {
                return characterComparison;
            }

            leftIndex++;
            rightIndex++;
        }

        var lengthComparison = left.Length.CompareTo(right.Length);
        return lengthComparison != 0 ? lengthComparison : StringComparer.Ordinal.Compare(left, right);
    }

    private static int CompareNumbers(string left, ref int leftIndex, string right, ref int rightIndex)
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
            var digitComparison = left[leftSignificantStart + index].CompareTo(right[rightSignificantStart + index]);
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
