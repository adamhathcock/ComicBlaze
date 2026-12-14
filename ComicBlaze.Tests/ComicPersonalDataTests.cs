using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Components;
using ComicBlaze.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Xunit;

namespace ComicBlaze.Tests;

public sealed class ComicPersonalDataTests
{
    [Fact]
    public async Task MetadataEditsSurviveReopeningAndCanBeRestoredWithoutChangingProgress()
    {
        var storage = new LocalStorage();
        var progress = new ComicReadingProgress(storage, NullLogger<ComicReadingProgress>.Instance);
        var log = NullLogger<ComicMetadataEdits>.Instance;
        var original = new ComicMetadata(new Dictionary<string, string>
        {
            ["Series"] = "Original", ["Year"] = "2020", ["PageCount"] = "45"
        }, ["Series", "PageCount"]);
        var comic = new StoredComicInfo("a", "example.cbz", 100, "", [], 44, Metadata: original);
        await progress.SaveAsync(comic.Id, 12);
        await new ComicMetadataEdits(storage, log).SaveAsync(comic, new Dictionary<string, string>
        {
            ["Series"] = " Updated ", ["Year"] = "", ["Writer"] = "Smith", ["PageCount"] = "2"
        });

        var reopened = new ComicMetadataEdits(storage, log);
        var edited = await reopened.LoadAsync(comic);
        Assert.Equal("Updated", edited.DisplayName);
        Assert.Equal("Smith", edited.Metadata!.Fields["Writer"]);
        Assert.Equal("45", edited.Metadata.Fields["PageCount"]);
        Assert.DoesNotContain("Year", edited.Metadata.Fields.Keys);
        Assert.Equal("Original (2020)", (await reopened.LoadAsync(comic with { Id = "b" })).DisplayName);

        await reopened.SaveAsync(edited, original.Fields);
        Assert.Equal(original, (await reopened.LoadAsync(comic)).Metadata);
        Assert.Equal(12, await progress.GetPageIndexAsync(comic.Id, 44));
    }

    [Fact]
    public async Task ReopeningUsesTheSavedPageForThatComicOnly()
    {
        var storage = new LocalStorage();
        var progress = new ComicReadingProgress(storage, NullLogger<ComicReadingProgress>.Instance);
        await progress.SaveAsync("example.cbz/id", 11);

        var reopened = new ComicReadingProgress(storage, NullLogger<ComicReadingProgress>.Instance);
        Assert.Equal(11, await reopened.GetPageIndexAsync("example.cbz/id", 12));
        Assert.Null(await reopened.GetPageIndexAsync("example.cbz/different-id", 12));
        Assert.Null(await reopened.GetPageIndexAsync("example.cbz/id", 11));
        await reopened.SaveAsync("example.cbz/id", 0);
        Assert.Equal(0, await reopened.GetPageIndexAsync("example.cbz/id", 12));
        await reopened.ForgetAsync("example.cbz/id");
        Assert.Null(await reopened.GetPageIndexAsync("example.cbz/id", 12));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("-1")]
    [InlineData("not a page")]
    public async Task MissingOrInvalidBookmarksHaveNoProgress(string? bookmark)
    {
        var storage = new LocalStorage { Values = { ["comic-blaze.bookmark:comic"] = bookmark } };
        var progress = new ComicReadingProgress(storage, NullLogger<ComicReadingProgress>.Instance);

        Assert.Null(await progress.GetPageIndexAsync("comic", 80));
    }

    // The fake implements the JS interop interface but never calls a browser.
#pragma warning disable BL0016
    private sealed class LocalStorage : IJSRuntime
    {
        public Dictionary<string, object?> Values { get; } = new();

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args)
        {
            return Handle<T>(identifier, args);
        }

        public ValueTask<T> InvokeAsync<T>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args
        ) => Handle<T>(identifier, args);

        private ValueTask<T> Handle<T>(string identifier, object?[]? args)
        {
            return (identifier, args) switch
            {
                ("localStorage.getItem", [string key]) => ValueTask.FromResult(
                    (T)Values.GetValueOrDefault(key)!
                ),
                ("localStorage.setItem", [string key, var value]) => Write<T>(key, value),
                ("localStorage.removeItem", [string key]) => Write<T>(key, null),
                _ => throw new NotSupportedException(identifier),
            };
        }

        private ValueTask<T> Write<T>(string key, object? value)
        {
            Values[key] = value;
            return ValueTask.FromResult(default(T)!);
        }
    }
#pragma warning restore BL0016
}
