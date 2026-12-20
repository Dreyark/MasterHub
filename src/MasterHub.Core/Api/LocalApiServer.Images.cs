using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MasterHub.Core.Api;

/// <summary><c>POST /api/images</c> (T-26): take a picture or the frames of an animation and give back the id a key refers to.</summary>
public sealed partial class LocalApiServer
{
    private AssistantImageStore Images => new(AssistantImageStore.FolderIn(_options.BaseDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub")));

    private (int Status, object? Payload) PostImage(string? body)
    {
        ImageRequest? request;
        try { request = body == null ? null : JsonSerializer.Deserialize<ImageRequest>(body, ApiJson.Options); }
        catch (JsonException ex) { return (400, new { error = "invalid JSON", detail = ex.Message }); }
        if (request == null || (request.Source == null) == (request.Frames == null))
            return (422, new { error = "give 'source' (one picture) or 'frames' (an animation), one of the two" });

        try
        {
            string id = request.Source != null ? Images.AddPicture(request.Source) : Images.AddAnimation(request.Frames, request.Fps ?? AssistantImageStore.MaxFps);
            return (200, new ImageResult(id));
        }
        catch (ImageRefusedException ex) { return (422, new { error = ex.Message }); }
    }

    /// <summary>Turns the image ids of the changes into files; an unknown id is an error of the change.</summary>
    private void ResolveImages(IReadOnlyList<ControlChange> changes, ValidationResult result)
    {
        for (int i = 0; i < changes.Count; i++)
        {
            string? image = changes[i].Image;
            if (string.IsNullOrEmpty(image)) continue;

            changes[i].ImagePath = string.Equals(image, "none", StringComparison.OrdinalIgnoreCase) ? "" : Images.PathOf(image);
            if (changes[i].ImagePath == null)
                result.Errors.Add($"controls[{i}].image '{image}' is not a known picture: add it first (POST /api/images), or use 'none'.");
        }
    }
}
