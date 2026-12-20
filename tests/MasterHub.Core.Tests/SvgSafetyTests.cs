using System.Net;
using System.Net.Sockets;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>Drawing an SVG from somewhere else calls no server and reads no file; what is inside the file is still drawn.</summary>
public sealed class SvgSafetyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_svg_" + Guid.NewGuid().ToString("N"));

    public SvgSafetyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static byte[] RedPng()
    {
        using var red = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(red);
        canvas.Clear(SKColors.Red);
        using var data = red.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private SKBitmap? Draw(string body, string before = "")
    {
        string path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllText(path, before + "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='10' height='10'>" + body + "</svg>");
        return SvgRasterizer.RasterizeSvg(path, 10, 10);
    }

    [Theory]
    [InlineData("<image width='10' height='10' href='URL/a.png'/>")]
    [InlineData("<image width='10' height='10' xlink:href='URL/b.png'/>")]
    [InlineData("<use xlink:href='URL/c.svg#x'/>")]
    [InlineData("<style>@import url('URL/d.css');</style><rect width='10' height='10' style='fill:url(URL/e.svg#g)'/>")]
    public async Task NothingIsFetched(string body)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
        var call = server.AcceptTcpClientAsync();
        var drawing = Task.Run(() => Draw(body.Replace("URL", url)));

        var first = await Task.WhenAny(call, drawing, Task.Delay(5000));
        if (first == drawing) first = await Task.WhenAny(call, Task.Delay(300));

        Assert.NotSame(call, first);
    }

    [Fact]
    public void ALocalFile_IsNotDrawn()
    {
        string png = Path.Combine(_dir, "local.png");
        File.WriteAllBytes(png, RedPng());

        using var bitmap = Draw($"<image width='10' height='10' href='{new Uri(png)}'/>");

        // the library draws a grey placeholder for what it may not load; the red of the file must not be there
        Assert.True(bitmap == null || bitmap.GetPixel(5, 5) != SKColors.Red);
    }

    [Fact]
    public void WhatIsInsideTheFile_IsStillDrawn()
    {
        using var embedded = Draw($"<image width='10' height='10' href='data:image/png;base64,{Convert.ToBase64String(RedPng())}'/>");
        using var referenced = Draw("<defs><rect id='r' width='10' height='10' fill='#00FF00'/></defs><use xlink:href='#r'/>");

        Assert.Equal(255, embedded!.GetPixel(5, 5).Red);
        Assert.Equal(255, referenced!.GetPixel(5, 5).Green);
    }
}
