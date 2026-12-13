using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ComicBlaze.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace ComicBlaze.Services;

public sealed class ComicMetadataEdits(IJSRuntime javascript, ILogger<ComicMetadataEdits> logger)
{
    private static string Key(string id) => $"comic-blaze.metadata:{id}";

    public async ValueTask<StoredComicInfo> LoadAsync(StoredComicInfo comic)
    {
        try
        {
            var json = await javascript.InvokeAsync<string?>("localStorage.getItem", Key(comic.Id));
            if (json is not null && JsonSerializer.Deserialize(json, MetadataJson.Default.Edits) is { } edits)
            {
                return Apply(comic, edits);
            }
        }
        catch (Exception ex) when (ex is JSException or JsonException)
        {
            logger.LogWarning(ex, "Unable to read metadata edits for {ComicId}.", comic.Id);
        }
        return comic;
    }

    public async Task<StoredComicInfo> SaveAsync(StoredComicInfo comic, IReadOnlyDictionary<string, string> draft)
    {
        var original = comic.OriginalMetadata ?? comic.Metadata!;
        var edits = new Dictionary<string, string>();
        foreach (var key in ComicMetadataReader.EditableFields)
        {
            if (draft.TryGetValue(key, out var value) && value.Trim() != original.Fields.GetValueOrDefault(key, ""))
            {
                // An empty override hides a field supplied by the archive or filename.
                edits[key] = value.Trim();
            }
        }
        try
        {
            if (edits.Count == 0)
            {
                await javascript.InvokeVoidAsync("localStorage.removeItem", Key(comic.Id));
            }
            else
            {
                await javascript.InvokeVoidAsync("localStorage.setItem", Key(comic.Id),
                    JsonSerializer.Serialize(edits, MetadataJson.Default.Edits));
            }
        }
        catch (JSException ex)
        {
            logger.LogWarning(ex, "Unable to save metadata edits for {ComicId}.", comic.Id);
            throw;
        }
        return Apply(comic, edits);
    }

    public async Task ForgetAsync(string id)
    {
        try
        {
            await javascript.InvokeVoidAsync("localStorage.removeItem", Key(id));
        }
        catch (JSException ex)
        {
            logger.LogWarning(ex, "Unable to remove metadata edits for {ComicId}.", id);
        }
    }

    private static StoredComicInfo Apply(StoredComicInfo comic, Dictionary<string, string> edits)
    {
        var original = comic.OriginalMetadata ?? comic.Metadata!;
        if (edits.Count == 0)
        {
            return comic with { Metadata = original, OriginalMetadata = null };
        }

        var fields = new Dictionary<string, string>(original.Fields);
        foreach (var key in ComicMetadataReader.EditableFields)
        {
            if (!edits.TryGetValue(key, out var value))
                continue;
            if (string.IsNullOrWhiteSpace(value))
                fields.Remove(key);
            else
                fields[key] = value;
        }
        return comic with { Metadata = original with { Fields = fields }, OriginalMetadata = original };
    }
}

[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "Edits")]
internal sealed partial class MetadataJson : JsonSerializerContext;
