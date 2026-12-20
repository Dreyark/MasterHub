using System;
using System.Collections.Generic;
using System.Text.Json;
using MasterHub.Core.Actions;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Api;

/// <summary>
/// <c>POST /api/preview</c> (T-04): what a key <i>would</i> look like, drawn by the same code that draws it on the deck, without
/// saving anything. For an assistant or a script that designs a key and wants to look at it before putting it on the deck.
/// </summary>
public sealed partial class LocalApiServer
{
    private (int Status, object? Payload) PostPreview(string? body, AssistantLimits? assistant)
    {
        ControlChange? change;
        try { change = body == null ? null : JsonSerializer.Deserialize<ControlChange>(body, ApiJson.Options); }
        catch (JsonException ex) { return (400, new { error = "invalid JSON", detail = ex.Message }); }
        if (change == null) return (400, new { error = "a key description is required" });

        if (string.IsNullOrWhiteSpace(change.Control)) change.Control = "keys.0";   // a preview needs no place on the deck

        // The same checks as a write, so a preview never shows something that could not be saved.
        var validation = ProfileValidator.Validate(new List<ControlChange> { change }, 1, assistant);
        if (change.Clear) validation.Errors.Add("controls[0]: a preview shows a key; 'clear' has nothing to draw.");
        if (ProfileValidator.ParseOtherControl(change.Control) != null) validation.Errors.Add("controls[0].control: a preview shows a key (keys.N).");
        ResolveImages(new List<ControlChange> { change }, validation);
        if (!validation.IsValid)
            return (422, new { error = "validation failed – nothing was drawn", errors = validation.Errors, warnings = validation.Warnings });

        var (png, hardwareBytes) = KeyPreview.Render(change);
        return (200, new
        {
            format = "png",
            width = KeyPreview.Size,
            height = KeyPreview.Size,
            hardwareBytes,
            data = Convert.ToBase64String(png),
            warnings = validation.Warnings
        });
    }
}

/// <summary>Draws one key the way the deck receives it (JPEG) and hands it over as a PNG.</summary>
public static class KeyPreview
{
    public const int Size = 72;

    /// <returns>The picture as PNG, and how many bytes the deck would get.</returns>
    public static (byte[] Png, int HardwareBytes) Render(ControlChange change)
    {
        var action = Enum.TryParse<DeckActionType>(change.Action, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : DeckActionType.None;
        int number = (ProfileValidator.ParseKeyIndex(change.Control) ?? 0) + 1;

        byte[] jpeg = ButtonImageRenderer.RenderCustomKeyJpeg(
            action, number, change.Title, change.Subtitle, change.BackgroundColorHex, change.TextColorHex, string.IsNullOrEmpty(change.ImagePath) ? null : change.ImagePath,
            style: change.Style?.ApplyTo(null));

        using var bitmap = SKBitmap.Decode(jpeg) ?? throw new InvalidOperationException("the key picture could not be read back");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), jpeg.Length);
    }
}
