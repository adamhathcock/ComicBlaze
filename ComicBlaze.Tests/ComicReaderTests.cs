using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Xunit;

namespace ComicBlaze.Tests;

public sealed class ComicReaderTests
{
    [Fact]
    public async Task OpensAsyncAndReadsNaturallyOrderedPagesWithoutCaching()
    {
        await using var reader = await ComicReader.OpenAsync(
            CreateArchive(),
            "sample.cbz",
            pageCacheByteLimit: 0
        );

        Assert.Collection(
            reader.Index,
            page => Assert.Equal("page2.jpg", page.Name),
            page => Assert.Equal("page10.jpg", page.Name)
        );

        var page = await reader.GetPageByIndex(0);

        Assert.NotNull(page);
        Assert.Equal(new byte[] { 2 }, page.Bytes);
    }

    [Fact]
    public async Task ImporterRetainsDisplayOrderWhenArchiveOrderDiffers()
    {
        await using var importer = await ComicArchiveImporter.OpenAsync(
            CreateArchive(),
            "sample.cbz"
        );

        var first = await importer.GetNextPageAsync();
        var second = await importer.GetNextPageAsync();
        var complete = await importer.GetNextPageAsync();
        var result = importer.Complete();

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(complete);
        Assert.Equal("page10.jpg", first.Page.Name);
        Assert.Equal("page2.jpg", second.Page.Name);
        Assert.Collection(
            result.Pages,
            page => Assert.Equal("page2.jpg", page.Name),
            page => Assert.Equal("page10.jpg", page.Name)
        );
        Assert.Equal(new[] { 1, 0 }, result.PageFileIndexes);
    }

    private static MemoryStream CreateArchive()
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "page10.jpg", [10]);
            WriteEntry(archive, "notes.txt", [0]);
            WriteEntry(archive, "page2.jpg", [2]);
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
    {
        using var entry = archive.CreateEntry(name).Open();
        entry.Write(bytes);
    }
}
