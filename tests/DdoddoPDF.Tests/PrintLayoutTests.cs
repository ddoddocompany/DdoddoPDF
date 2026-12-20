using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public class PrintLayoutTests
{
    [Fact]
    public void SameOrientation_FitsAndCenters()
    {
        var p = PrintPlacement.Fit(100, 200, 10, 10, 400, 600);
        Assert.False(p.Rotated);
        Assert.Equal((60.0, 10.0, 300.0, 600.0), (p.X, p.Y, p.Width, p.Height));
    }

    [Fact]
    public void LandscapePageOnPortraitPaper_Rotates()
    {
        var p = PrintPlacement.Fit(200, 100, 0, 0, 400, 800);
        Assert.True(p.Rotated);
        Assert.Equal((0.0, 0.0, 400.0, 800.0), (p.X, p.Y, p.Width, p.Height));
    }
}
