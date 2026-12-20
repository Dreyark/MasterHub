using MasterHub.Core.Rendering;
using SkiaSharp;
using Xunit;

namespace MasterHub.Tests;

public class ColorContrastTests
{
    [Fact]
    public void TheRatio_RunsFromOneToTwentyOne_EitherWayRound()
    {
        Assert.Equal(21.0, ColorContrast.Ratio(SKColors.White, SKColors.Black), 3);
        Assert.Equal(21.0, ColorContrast.Ratio(SKColors.Black, SKColors.White), 3);
        Assert.Equal(1.0, ColorContrast.Ratio(SKColors.Navy, SKColors.Navy), 3);
    }
}
