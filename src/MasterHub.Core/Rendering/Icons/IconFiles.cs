using System.Text;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Core.Rendering.Icons;

/// <summary>
/// Turns a library icon into a picture file of the key (T-21a). The tinted SVG goes into the media store under a name made
/// from its content, so the key uses the normal picture path: the renderer, the active state, zoom/move, backups and
/// <c>.mhdeck</c> packages all work with it without knowing that it came from the library.
/// </summary>
public static class IconFiles
{
    private const int EmojiSide = 144;

    /// <summary>The path of the stored SVG, or <c>null</c> for an unknown icon.</summary>
    public static string? Save(IIconLibrary library, IMediaStore store, string name, string tintHex, int paddingPercent = 18)
    {
        string? svg = library.BuildSvg(name, tintHex, paddingPercent);
        return svg == null ? null : store.ImportBytes(Encoding.UTF8.GetBytes(svg), ".svg");
    }

    /// <summary>The same for a reference: an emoji is stored as a PNG. <c>null</c> for a file or for what cannot be drawn.</summary>
    public static string? Save(IconRef icon, IIconLibrary library, IMediaStore store, string tintHex) => icon.Kind switch
    {
        IconRefKind.Lucide => Save(library, store, icon.Value, tintHex),
        IconRefKind.Emoji => ButtonImageRenderer.RenderEmojiPng(icon.Value, tintHex, EmojiSide) is { } png ? store.ImportBytes(png, ".png") : null,
        _ => null
    };
}
