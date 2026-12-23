using MasterHub.Core.Profiles;
using SkiaSharp;

namespace MasterHub.Core.Rendering.Scenes;

/// <summary>The still picture of a scene for the list it is chosen from.</summary>
public static class DeckSceneThumbnail
{
    public const int Width = 120;
    public const int Height = 68;

    /// <summary>A PNG of the scene in its own colour, a few seconds after its start.</summary>
    public static byte[] RenderPng(DeckSceneKind kind)
    {
        using var scene = DeckScene.Create(new DeckSceneModel { Kind = kind }, seed: 7);
        for (int i = 0; i < 12; i++) scene.Advance(DeckScene.MaxStep);

        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Scale((float)Width / ButtonImageRenderer.PanelWidth, (float)Height / ButtonImageRenderer.PanelHeight);
        scene.DrawUnder(surface.Canvas);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
