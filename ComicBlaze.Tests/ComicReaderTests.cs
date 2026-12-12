using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Text;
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

    [Fact]
    public async Task NestedComicInfoOverridesOnlyPopulatedFields()
    {
        const string name = "Absolute Wonder Woman 005 (2025) (Digital) (Group).cbz";
        const string xml = """
            <ComicInfo xmlns="urn:comic">
              <Series>  Wonder Woman </Series><Issue>7</Issue><writer>Kelly Thompson</writer>
              <Year> </Year><PageCount>1</PageCount><Pages><Page Image="0"/></Pages>
            </ComicInfo>
            """;
        await using var importer = await ComicArchiveImporter.OpenAsync(CreateArchive(xml), name);
        while (await importer.GetNextPageAsync() is not null) { }
        var result = importer.Complete();
        var metadata = ComicMetadataReader.Resolve(name, result.EmbeddedFields);
        Assert.Equal("Wonder Woman #7 (2025)", metadata.DisplayName(name));
        Assert.Equal("Kelly Thompson", metadata.Fields["Writer"]);
        Assert.Contains("Number", metadata.EmbeddedFields);
        Assert.DoesNotContain("Year", metadata.EmbeddedFields);
        Assert.Equal("1", metadata.Fields["PageCount"]);
        Assert.Equal(2, result.Pages.Count);
        Assert.False(
            new StoredComicInfo(
                "id",
                name,
                0,
                "",
                result.Pages,
                result.Pages.Count,
                Metadata: metadata
            ).IsLikelyStandaloneCover
        );
    }

    [Theory]
    [InlineData("<ComicInfo><Series>Incomplete")]
    [InlineData(
        "<!DOCTYPE ComicInfo [<!ENTITY a 'unsafe'>]><ComicInfo><Series>&a;</Series></ComicInfo>"
    )]
    public async Task InvalidMetadataDoesNotBlockPageExtraction(string xml)
    {
        const string name = "Absolute Batman 008 (2025) (Digital) (Shan-Empire).cbz";
        await using var importer = await ComicArchiveImporter.OpenAsync(CreateArchive(xml), name);
        while (await importer.GetNextPageAsync() is not null) { }
        var result = importer.Complete();
        Assert.Null(result.EmbeddedFields);
        Assert.Equal(2, result.Pages.Count);
        var metadata = ComicMetadataReader.Resolve(name, result.EmbeddedFields);
        Assert.Equal("Absolute Batman #8 (2025)", metadata.DisplayName(name));
        Assert.Equal("Shan-Empire", metadata.Fields["Release group"]);
    }

    [Fact]
    public void VolumeTitleAndYearFillComicInfoGaps()
    {
        const string name =
            "The Sandman Vol. 03 - Dream Country - 30th Anniversary Edition (2018) (digital) (Group).cbr";
        var metadata = ComicMetadataReader.Resolve(name, new() { ["Series"] = "Sandman" });
        Assert.Equal(
            "Sandman Vol. 3 — Dream Country - 30th Anniversary Edition (2018)",
            metadata.DisplayName(name)
        );
        Assert.DoesNotContain("Number", metadata.Fields.Keys);
    }

    [Fact]
    public async Task SequentialArchiveReadsXmlAfterTheLastPage()
    {
        const string name = "The Sandman Vol. 03 - Dream Country (2018).tar.gz";
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip))
        {
            tar.WriteEntry(
                new PaxTarEntry(TarEntryType.RegularFile, "01.jpg")
                {
                    DataStream = new MemoryStream([1]),
                }
            );
            tar.WriteEntry(
                new PaxTarEntry(TarEntryType.RegularFile, "ComicInfo.xml")
                {
                    DataStream = new MemoryStream(
                        Encoding.UTF8.GetBytes(
                            "<ComicInfo><Title>v03 - Dream Country</Title><Series>Sandman</Series></ComicInfo>"
                        )
                    ),
                }
            );
        }
        stream.Position = 0;
        await using var importer = await ComicArchiveImporter.OpenAsync(stream, name);
        Assert.NotNull(await importer.GetNextPageAsync());
        Assert.Null(await importer.GetNextPageAsync());
        var metadata = ComicMetadataReader.Resolve(name, importer.Complete().EmbeddedFields);
        Assert.Equal("Sandman Vol. 3 — Dream Country (2018)", metadata.DisplayName(name));
        Assert.Equal("v03 - Dream Country", metadata.Fields["Title"]);
    }

    [Fact]
    public void SingleImageVariantIsIdentifiedAsLikelyCover()
    {
        const string name = "Absolute Batman 001 (2024) (Jim Lee Variant) (Digital) (Group).cbz";
        var metadata = ComicMetadataReader.Resolve(name);
        var comic = new StoredComicInfo(
            "id",
            name,
            0,
            "",
            [new("cover.jpg", "image/jpeg")],
            1,
            Metadata: metadata
        );
        Assert.True(comic.IsLikelyStandaloneCover);
        Assert.Equal("Jim Lee Variant", metadata.Fields["Variant"]);
    }

    private static MemoryStream CreateArchive(string? xml = null)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "page10.jpg", [10]);
            WriteEntry(archive, "notes.txt", [0]);
            WriteEntry(archive, "page2.jpg", [2]);
            if (xml is not null)
            {
                WriteEntry(archive, "book/COMICINFO.Xml", Encoding.UTF8.GetBytes(xml));
            }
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
