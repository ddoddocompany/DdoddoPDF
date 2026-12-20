using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public class PageNavigationHelperTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(270, 270)]
    [InlineData(-90, 270)]
    [InlineData(-450, 270)]
    [InlineData(360, 0)]
    [InlineData(450, 90)]
    [InlineData(1080, 0)]
    [InlineData(44, 0)]
    [InlineData(46, 90)]
    [InlineData(135, 180)]
    [InlineData(225, 270)]
    [InlineData(int.MinValue, 270)]
    [InlineData(int.MaxValue, 90)]
    public void NormalizeRotation_ReturnsNearestRightAngle(int input, int expected)
    {
        Assert.Equal(expected, PageNavigationHelper.NormalizeRotation(input));
    }

    [Fact]
    public void ConsecutiveRotations_WrapInBothDirections()
    {
        var clockwise = 0;
        for (var i = 0; i < 5; i++) clockwise = PageNavigationHelper.RotateClockwise(clockwise);
        Assert.Equal(90, clockwise);

        var counterClockwise = 0;
        for (var i = 0; i < 5; i++) counterClockwise = PageNavigationHelper.RotateCounterClockwise(counterClockwise);
        Assert.Equal(270, counterClockwise);
        Assert.Equal(0, PageNavigationHelper.RotateClockwise(-90));
    }

    [Theory]
    [InlineData(0, 100, 200)]
    [InlineData(90, 200, 100)]
    [InlineData(180, 100, 200)]
    [InlineData(270, 200, 100)]
    [InlineData(-90, 200, 100)]
    [InlineData(450, 200, 100)]
    public void GetRotatedSize_SwapsDimensionsOnlyForQuarterTurns(int degrees, double width, double height)
    {
        Assert.Equal((width, height), PageNavigationHelper.GetRotatedSize(100, 200, degrees));
    }

    [Theory]
    [InlineData("https://example.com/path", "https")]
    [InlineData("http://example.com", "http")]
    [InlineData("mailto:reader@example.com", "mailto")]
    public void TryValidateExternalUri_AllowsSupportedSchemes(string rawUri, string expectedScheme)
    {
        Assert.True(PageNavigationHelper.TryValidateExternalUri(rawUri, out var safeUri));
        Assert.NotNull(safeUri);
        Assert.Equal(expectedScheme, safeUri!.Scheme);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("C:\\Windows\\notepad.exe")]
    [InlineData("not a uri")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https:///missing-host")]
    [InlineData("mailto:")]
    public void TryValidateExternalUri_RejectsUnsafeOrInvalidValues(string rawUri)
    {
        Assert.False(PageNavigationHelper.TryValidateExternalUri(rawUri, out var safeUri));
        Assert.Null(safeUri);
    }
}

