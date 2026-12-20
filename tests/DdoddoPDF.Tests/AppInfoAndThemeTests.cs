using System.Text.RegularExpressions;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class AppInfoAndThemeTests
{
    [Fact]
    public void GetDisplayVersion_ReturnsVersionWithoutBuildMetadata()
    {
        var version = AppInfo.GetDisplayVersion();

        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.DoesNotContain("+", version);
    }

    [Fact]
    public void BuildReportMailto_EncodesReportSubject()
    {
        var mailto = AppInfo.BuildReportMailto("1.2.3");
        var expectedSubject = Uri.EscapeDataString("[또또PDF리더 1.2.3] 문제 신고");

        Assert.Equal($"mailto:{AppInfo.ReportMail}?subject={expectedSubject}", mailto);
    }

    [Theory]
    [InlineData(AppThemeMode.System, false, false)]
    [InlineData(AppThemeMode.System, true, true)]
    [InlineData(AppThemeMode.Light, true, false)]
    [InlineData(AppThemeMode.Dark, false, true)]
    public void Resolve_SelectsExpectedPalette(AppThemeMode mode, bool systemIsDark, bool expectedDark)
    {
        var resolved = UiThemePalette.Resolve(mode, systemIsDark);

        Assert.Same(expectedDark ? UiThemePalette.Dark : UiThemePalette.Light, resolved);
    }

    [Theory]
    [InlineData(AppThemeMode.System, false)]
    [InlineData(AppThemeMode.System, true)]
    [InlineData(AppThemeMode.Light, false)]
    [InlineData(AppThemeMode.Dark, true)]
    public void Resolve_ReturnsPaletteWithValidHexColors(AppThemeMode mode, bool systemIsDark)
    {
        var palette = UiThemePalette.Resolve(mode, systemIsDark);
        var colors = new[]
        {
            palette.Accent, palette.AccentHover, palette.AccentSoft, palette.Background,
            palette.Surface, palette.Panel, palette.Ink, palette.Muted, palette.Line,
            palette.ToastBg, palette.ToastErrorBg, palette.ToastFg
        };

        Assert.All(colors, color => Assert.Matches(new Regex("^#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?$"), color));
    }
}
