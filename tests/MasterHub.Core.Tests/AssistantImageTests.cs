using System.Text;
using MasterHub.Core.Api;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>Pictures and animations an assistant makes for keys (T-26).</summary>
public sealed class AssistantImageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_images_" + Guid.NewGuid().ToString("N"));
    private AssistantImageStore Store => new(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string Square(string color) =>
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'><rect width='10' height='10' fill='{color}'/></svg>";

    private static string Noise(int seed)
    {
        var random = new Random(seed);
        using var bitmap = new SKBitmap(72, 72, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int x = 0; x < 72; x++)
            for (int y = 0; y < 72; y++)
                bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    [Fact]
    public void APicture_IsDrawnAgain_AndFoundByItsId()
    {
        string id = Store.AddPicture(Square("#ff0000"));

        using var saved = SKBitmap.Decode(Store.PathOf(id));
        Assert.Equal((144, 144), (saved.Width, saved.Height));
        Assert.Equal(new SKColor(255, 0, 0), saved.GetPixel(72, 72));
        Assert.Equal(id, Store.AddPicture(Square("#ff0000")));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void AnAnimation_PlaysTenFramesASecond_AndKeepsItsColours()
    {
        string id = Store.AddAnimation(new[] { Square("#ff0000"), Square("#0000ff") }, 2);

        using var codec = SKCodec.Create(Store.PathOf(id));
        Assert.Equal(10, codec.FrameCount);   // two frames of half a second each
        using var frame = new SKBitmap(codec.Info.Width, codec.Info.Height);
        Assert.Equal(SKCodecResult.Success, codec.GetPixels(frame.Info, frame.GetPixels(), new SKCodecOptions(7)));
        Assert.Equal(new SKColor(0, 0, 255), frame.GetPixel(36, 36));
    }

    [Fact]
    public void ABusyPicture_FillsTheCodeTable_AndStillReadsBack()
    {
        string id = Store.AddAnimation(new[] { Noise(1), Noise(2) }, 10);

        using var codec = SKCodec.Create(Store.PathOf(id));
        using var frame = new SKBitmap(codec.Info.Width, codec.Info.Height);
        Assert.Equal(SKCodecResult.Success, codec.GetPixels(frame.Info, frame.GetPixels(), new SKCodecOptions(1)));
        using var source = SKBitmap.Decode(Convert.FromBase64String(Noise(2)));
        double error = Enumerable.Range(0, 72).Average(i => Math.Abs(source.GetPixel(i, i).Red - frame.GetPixel(i, i).Red));
        Assert.True(error < 64, $"mean error {error}");   // 256 colours for noise: rough, but the same picture
    }

    [Theory]
    [InlineData("")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("<!DOCTYPE svg [<!ENTITY a 'aaaa'>]><svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("aGVsbG8=")]
    public void WhatIsNotAPicture_IsRefused(string source) => Assert.Throws<ImageRefusedException>(() => Store.AddPicture(source));

    [Fact]
    public void TooLongOrTooFast_IsRefused()
    {
        var frames = Enumerable.Repeat(Square("#000000"), 20).ToArray();

        Assert.Throws<ImageRefusedException>(() => Store.AddAnimation(frames, 1));   // 20 seconds
        Assert.Throws<ImageRefusedException>(() => Store.AddAnimation(frames, 30));
        Assert.Throws<ImageRefusedException>(() => Store.AddAnimation(frames.Take(1).ToArray(), 5));
    }

    [Theory]
    [InlineData("..\\..\\api-token")]
    [InlineData("C:\\secret.png")]
    [InlineData("img-0000000000000000.png")]
    [InlineData(null)]
    public void OnlyAnIdOfAStoredPicture_LeadsToAFile(string? id) => Assert.Null(Store.PathOf(id));

    [Fact]
    public void AKeyGetsThePicture_AndLosesItWhenCleared()
    {
        var profile = new MasterHub.Core.Profiles.ProfileModel();
        var set = new ControlChange { Control = "keys.0", Image = "img-x", ImagePath = "p.png" };
        Assert.True(ProfileValidator.Validate(new[] { set }).IsValid);

        ProfileValidator.Apply(profile, new[] { set });
        Assert.Equal("p.png", profile.Keys.Single(k => k.Index == 0).ImagePath);

        ProfileValidator.Apply(profile, new[] { new ControlChange { Control = "keys.0", Clear = true } });
        Assert.Equal("", profile.Keys.Single(k => k.Index == 0).ImagePath);

        Assert.False(ProfileValidator.Validate(new[] { new ControlChange { Control = "keys.0:hold", Action = "MediaNext", Image = "img-x" } }).IsValid);
    }
}
