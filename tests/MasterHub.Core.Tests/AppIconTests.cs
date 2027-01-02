using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>W-01: the programs, the shortcuts and the installer show the icon of MasterHub, not the one of Windows.</summary>
public class AppIconTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MasterHub.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository was not found");
    }

    private static string IconFile => Path.Combine(Root(), "src", "MasterHub.Avalonia", "MasterHub.ico");

    [Theory]
    [InlineData("src/MasterHub.Avalonia/MasterHub.Avalonia.csproj", "ApplicationIcon")]
    [InlineData("src/MasterHub.Cli/MasterHub.Cli.csproj", "ApplicationIcon")]
    [InlineData("installer/MasterHub.iss", "SetupIconFile")]
    public void TheIcon_IsSet_AndTheFileIsThere(string file, string setting)
    {
        string path = Path.Combine(Root(), file);
        var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), setting + @"(?:>|=)([^<\r\n]+)");

        Assert.True(match.Success, $"{file} sets no {setting}");
        string icon = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, match.Groups[1].Value.Trim()));
        Assert.Equal(Path.GetFullPath(IconFile), icon);
        Assert.True(File.Exists(icon));
    }

    [Fact]
    public void TheFile_HoldsTheDrawing_InEverySize()
    {
        byte[] ico = File.ReadAllBytes(IconFile);
        Assert.Equal(AppIcon.Sizes.Length, BitConverter.ToInt16(ico, 4));

        for (int i = 0; i < AppIcon.Sizes.Length; i++)
        {
            int size = AppIcon.Sizes[i], entry = 6 + 16 * i;
            Assert.Equal(size % 256, ico[entry]);
            int length = BitConverter.ToInt32(ico, entry + 8), offset = BitConverter.ToInt32(ico, entry + 12);
            Assert.True(offset + length <= ico.Length);
            using var drawn = AppIcon.Draw(size);

            if (size == 256)
            {
                using var png = SKBitmap.Decode(ico.AsSpan(offset, length));
                Assert.Equal((256, 256), (png.Width, png.Height));
                Assert.Equal(drawn.GetPixel(128, 20), png.GetPixel(128, 20));
                continue;
            }

            // another version of Skia may round an edge differently: a few pixels, never the picture
            int different = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int at = offset + 40 + ((size - 1 - y) * size + x) * 4;
                    var c = drawn.GetPixel(x, y);
                    if (Math.Abs(c.Blue - ico[at]) + Math.Abs(c.Green - ico[at + 1]) + Math.Abs(c.Red - ico[at + 2]) + Math.Abs(c.Alpha - ico[at + 3]) > 60) different++;
                }
            Assert.True(different <= size * size / 20, $"{size} px: {different} pixels differ; write the file again with AppIcon.WriteIco");
        }
    }
}
