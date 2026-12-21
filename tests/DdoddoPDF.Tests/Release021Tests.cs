using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class Release021Tests
{
    /// <summary>화면에서 글자(앞)와 바탕(뒤)으로 겹쳐 쓰는 조합. 글자를 새 바탕에 얹으면 여기에 더한다.</summary>
    private static readonly (string Text, string Back)[] Pairs =
    [
        ("Ink", "Background"), ("Ink", "Surface"), ("Ink", "Panel"), ("Ink", "AccentSoft"),
        ("Ink", "MatchBg"), ("Ink", "CurrentMatchBg"),
        ("Muted", "Surface"), ("Muted", "Panel"),
        ("Accent", "Surface"), ("Accent", "Panel"),
        ("OnAccent", "Accent"), ("OnAccent", "AccentHover"),
        ("ToastFg", "ToastBg"), ("ToastFg", "ToastErrorBg"),
    ];

    public static TheoryData<bool, string, string> ThemePairs()
    {
        var data = new TheoryData<bool, string, string>();
        foreach (bool dark in new[] { false, true })
            foreach (var (text, back) in Pairs) data.Add(dark, text, back);
        return data;
    }

    private static UiThemePalette Palette(bool dark) => dark ? UiThemePalette.Dark : UiThemePalette.Light;

    private static string Color(UiThemePalette palette, string name)
        => (string)typeof(UiThemePalette).GetProperty(name)!.GetValue(palette)!;

    [Theory]
    [MemberData(nameof(ThemePairs))]
    public void TextAndBackground_MeetContrast(bool dark, string text, string back)
    {
        var p = Palette(dark);

        double ratio = ColorContrast.Ratio(Color(p, text), Color(p, back), under: p.Surface);

        Assert.True(ratio >= 4.5, $"{(dark ? "Dark" : "Light")} {text} on {back}: {ratio:0.00}");
    }

    [Theory]
    [InlineData("#000000", "#FFFFFF", 21)]
    [InlineData("#FFFFFF", "#000000", 21)]
    [InlineData("#777777", "#FFFFFF", 4.48)]
    [InlineData("#00000000", "#FFFFFF", 1)]     // 완전히 투명한 글자는 바탕과 같다
    public void Ratio_FollowsWcag(string text, string back, double expected)
        => Assert.Equal(expected, ColorContrast.Ratio(text, back), 0.01);

    [Fact]
    public void Ratio_RejectsInvalidColor() => Assert.Throws<FormatException>(() => ColorContrast.Ratio("red", "#FFFFFF"));

    /// <summary>App.xaml 의 시작 색은 밝은 팔레트와 같아야 한다.</summary>
    [Fact]
    public void AppXamlDefaults_MatchLightPalette()
    {
        string xaml = File.ReadAllText(Path.Combine(AppSource(), "App.xaml"));
        var brushes = Regex.Matches(xaml, "<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]+)\"/>");

        Assert.NotEmpty(brushes);
        foreach (Match m in brushes)
        {
            string key = m.Groups[1].Value switch { "Card" => "Surface", "Backdrop" => "Background", var k => k };
            Assert.Equal(Color(UiThemePalette.Light, key), m.Groups[2].Value);
        }
    }

    [Fact]
    public void Capture_AcceptsOutputAndOptionalDocument()
    {
        Assert.True(CaptureScreenshotArguments.TryParse(["--capture-screenshot", "out.png"], out var output, out var document));
        Assert.Equal("out.png", output);
        Assert.Null(document);

        Assert.True(CaptureScreenshotArguments.TryParse(["--capture-screenshot", "out.png", "샘플 문서.pdf"], out output, out document));
        Assert.Equal("out.png", output);
        Assert.Equal("샘플 문서.pdf", document);
    }

    [Theory]
    [InlineData]
    [InlineData("문서.pdf")]
    public void Capture_IsOffForNormalStart(params string[] args)
    {
        Assert.True(CaptureScreenshotArguments.TryParse(args, out var output, out var document));
        Assert.Null(output);
        Assert.Null(document);
    }

    [Theory]
    [InlineData("--capture-screenshot")]
    [InlineData("--capture-screenshot", "")]
    [InlineData("--capture-screenshot", "out.png", "a.pdf", "b.pdf")]
    [InlineData("a.pdf", "--capture-screenshot", "out.png")]
    [InlineData("--capture-screenshot", "out.png", "--capture-screenshot")]
    public void Capture_RejectsMissingOrAmbiguousArguments(params string[] args)
    {
        Assert.False(CaptureScreenshotArguments.TryParse(args, out var output, out var document));
        Assert.Null(output);
        Assert.Null(document);
    }

    private static string AppSource([CallerFilePath] string testFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile)!, "..", "..", "src", "DdoddoPDF.App"));
}
