using System;
using System.IO;
using SharpCompress.Readers;

namespace ComicBlaze.Components;

internal static class ComicArchiveOptions
{
    public static ReaderOptions CreateReaderOptions(string? fileName)
    {
        return ReaderOptions
            .ForExternalStream.WithLeaveStreamOpen(false)
            .WithExtensionHint(GetExtensionHint(fileName));
    }

    public static bool CanTryDirectReading(string fileName) =>
        GetExtensionHint(fileName) is "zip" or "rar" or "7z" or "tar";

    private static string? GetExtensionHint(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var lowerFileName = fileName.ToLowerInvariant();
        if (
            lowerFileName.EndsWith(".tar.gz", StringComparison.Ordinal)
            || lowerFileName.EndsWith(".tgz", StringComparison.Ordinal)
        )
        {
            return "tar.gz";
        }

        return Path.GetExtension(lowerFileName) switch
        {
            ".cbz" => "zip",
            ".cbr" => "rar",
            ".cb7" => "7z",
            ".cbt" => "tar",
            "." => null,
            var extension => extension.TrimStart('.'),
        };
    }
}
