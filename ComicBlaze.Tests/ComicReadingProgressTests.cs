using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ComicBlaze.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Xunit;

namespace ComicBlaze.Tests;

public sealed class ComicReadingProgressTests
{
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
