using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.UiTests;

/// <summary>The messages of a deck without a dial, composed as the case shows them, for a look by eye (<c>mh_shots</c>).</summary>
public sealed class DeckMessageShotTests
{
    [Fact]
    public void Shots()
    {
        Save("deck_message", ButtonImageRenderer.RenderDeckMessage("CI", "Build gotowy", "#00ff00"));
        Save("deck_message_long", ButtonImageRenderer.RenderDeckMessage("Wdrożenie", "Zażółć gęślą jaźń: testy przeszły, można wydawać nową wersję jeszcze dziś wieczorem", null));
        Save("deck_message_short", ButtonImageRenderer.RenderDeckMessage("", "Gotowe! Żółć OK", "#ff8c00"));
        Save("deck_medium", ButtonImageRenderer.RenderDeckMessage("Testy", "Wszystkie przeszły pomyślnie", "#00ff00"));
        Save("deck_sentence", ButtonImageRenderer.RenderDeckMessage("", "Build gotowy do wydania", "#ff8c00"));
        Save("deck_status", ButtonImageRenderer.RenderStatusKeys("Teraz", "Pracuję nad raportem", "#00aaff"));
    }

    private static void Save(string name, IReadOnlyDictionary<int, byte[]> keys)
    {
        const int margin = 14;
        using var surface = SKSurface.Create(new SKImageInfo(ButtonImageRenderer.PanelWidth + margin * 2, ButtonImageRenderer.PanelHeight + margin * 2));
        surface.Canvas.Clear(new SKColor(0x30, 0x30, 0x34));
        for (int key = 0; key < 15; key++)
        {
            float x = margin + key % 5 * ButtonImageRenderer.KeyPitchX, y = margin + key / 5 * ButtonImageRenderer.KeyPitchY;
            using var picture = SKImage.FromEncodedData(keys.TryGetValue(key, out var jpeg) ? jpeg : ButtonImageRenderer.GetBlankJpeg());
            surface.Canvas.DrawImage(picture, x, y, SKSamplingOptions.Default);
        }

        string dir = Environment.GetEnvironmentVariable("MH_SHOTS") ?? Path.Combine(Path.GetTempPath(), "mh_shots");
        Directory.CreateDirectory(dir);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), data.ToArray());
    }
}
