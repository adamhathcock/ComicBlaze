using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using SharpCompress.Common;

namespace ComicBlaze.Components;

public sealed record ComicMetadata(
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<string> EmbeddedFields
)
{
    public string DisplayName(string fileName)
    {
        var name = Fields.GetValueOrDefault("Series") ?? Path.GetFileNameWithoutExtension(fileName);
        if (Fields.TryGetValue("Volume", out var volume))
        {
            name += $" Vol. {volume}";
        }
        if (Fields.TryGetValue("Number", out var number))
        {
            name += $" #{number}";
        }
        if (Fields.TryGetValue("Title", out var title))
        {
            // Some editions include the volume in the embedded title as well.
            var prefix = Regex.Match(title, @"(?i)^v(?:ol\.?)?\s*0*(\d+)\s*[-–—:]\s*");
            if (prefix.Success && prefix.Groups[1].Value == volume)
            {
                title = title[prefix.Length..];
            }
            if (title.Length > 0 && !name.Equals(title, StringComparison.OrdinalIgnoreCase))
            {
                name += $" — {title}";
            }
        }
        if (Fields.TryGetValue("Year", out var year))
        {
            name += $" ({year})";
        }
        return name;
    }
}

internal static class ComicMetadataReader
{
    private const int MaxXmlBytes = 1024 * 1024;
    private static readonly string[] FieldNames =
    [
        "Series",
        "Number",
        "Issue",
        "Volume",
        "Title",
        "Year",
        "Month",
        "Day",
        "Writer",
        "Penciller",
        "Inker",
        "Colorist",
        "Letterer",
        "CoverArtist",
        "Publisher",
        "Imprint",
        "Genre",
        "Summary",
        "LanguageISO",
        "Format",
        "Web",
        "Notes",
        "PageCount",
    ];

    internal static readonly string[] EditableFields =
        [.. FieldNames.Where(name => name is not ("Issue" or "PageCount")), "Edition", "Variant", "Release group"];

    internal static bool IsComicInfo(IEntry entry) =>
        !entry.IsDirectory
        && string.Equals(
            Path.GetFileName(entry.Key?.Replace('\\', '/')),
            "ComicInfo.xml",
            StringComparison.OrdinalIgnoreCase
        )
        && !entry.IsEncrypted
        && entry.Size is > 0 and <= MaxXmlBytes;

    internal static async Task<Dictionary<string, string>?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = MaxXmlBytes,
            }
        );
        try
        {
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
            if (
                document.Root?.Name.LocalName.Equals(
                    "ComicInfo",
                    StringComparison.OrdinalIgnoreCase
                ) != true
            )
            {
                return null;
            }

            var fields = new Dictionary<string, string>();
            foreach (var element in document.Root.Elements())
            {
                if (element.HasElements)
                    continue;
                var key = FieldNames.FirstOrDefault(name =>
                    name.Equals(element.Name.LocalName, StringComparison.OrdinalIgnoreCase)
                );
                if (key is not null && element.Value.Trim() is { Length: > 0 } value)
                {
                    fields.TryAdd(key, value);
                }
            }
            if (fields.Remove("Issue", out var issue))
            {
                fields.TryAdd("Number", issue);
            }
            return fields;
        }
        catch (XmlException)
        {
            // Optional metadata must not prevent reading an otherwise valid comic.
            return null;
        }
    }

    internal static ComicMetadata Resolve(
        string fileName,
        Dictionary<string, string>? embedded = null
    )
    {
        var fields = embedded is null ? new Dictionary<string, string>() : new(embedded);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var tags = Regex.Matches(stem, @"\(([^()]+)\)");
        var name = tags.Count == 0 ? stem : stem[..tags[0].Index].Trim();
        foreach (Match match in tags)
        {
            var tag = match.Groups[1].Value.Trim();
            if (Regex.IsMatch(tag, @"^\d{4}$"))
            {
                fields.TryAdd("Year", tag);
            }
            else if (tag.StartsWith("digital", StringComparison.OrdinalIgnoreCase))
            {
                fields.TryAdd("Format", tag);
            }
            else if (Regex.IsMatch(tag, @"(?i)\bvar(iant)?\b"))
            {
                fields.TryAdd("Variant", tag);
            }
            else if (match.Index + match.Length == stem.Length && tags.Count > 1)
            {
                fields.TryAdd("Release group", tag);
            }
            else if (tag.Length > 0)
            {
                fields.TryAdd("Edition", tag);
            }
        }

        var volume = Regex.Match(name, @"(?i)\s+v(?:ol\.?)?\s*(\d+)\b");
        if (volume.Success)
        {
            fields.TryAdd("Volume", Unpad(volume.Groups[1].Value));
            name = name.Remove(volume.Index, volume.Length);
        }
        var issue = Regex.Match(name, @"\s+#?(\d+(?:\.\d+)?[a-zA-Z]?)(?:\s+-\s+(.+))?$");
        if (issue.Success)
        {
            fields.TryAdd("Number", Unpad(issue.Groups[1].Value));
            if (issue.Groups[2].Success)
            {
                fields.TryAdd("Title", issue.Groups[2].Value);
            }
            name = name[..issue.Index];
        }
        else
        {
            var parts = name.Split(" - ", 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2)
            {
                name = parts[0];
                // A standalone book may already have its complete name in Series.
                if (
                    !fields.TryGetValue("Series", out var series)
                    || !series.Contains(
                        ": " + parts[1].Split(" - ")[0],
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    fields.TryAdd("Title", parts[1]);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            fields.TryAdd("Series", name.Trim());
        }
        return new ComicMetadata(fields, embedded?.Keys.ToArray() ?? []);
    }

    private static string Unpad(string number)
    {
        var start = 0;
        while (start + 1 < number.Length && number[start] == '0' && char.IsDigit(number[start + 1]))
        {
            start++;
        }
        return number[start..];
    }
}
