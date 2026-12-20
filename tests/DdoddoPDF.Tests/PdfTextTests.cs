using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public class PdfTextTests
{
    private static Task<PdfDocument> Open(params string[] pages)
        => PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.CreateText(pages)));

    [Fact]
    public async Task GetText_ReadsKoreanAndEnglish()
    {
        using var doc = await Open("Hello 또또 PDF", "둘째 쪽");
        Assert.Equal("Hello 또또 PDF", await doc.GetTextAsync(0, 0, int.MaxValue));
        Assert.Equal("또또", await doc.GetTextAsync(0, 6, 2));
        Assert.Equal("둘째 쪽", await doc.GetTextAsync(1, 0, int.MaxValue));
    }

    [Fact]
    public async Task Find_CountsMatchesAndGivesRectsFromTopLeft()
    {
        using var doc = await Open("또또 abc 또또");

        var found = await doc.FindOnPageAsync(0, "또또", matchCase: false);

        Assert.Equal([(0, 2), (7, 2)], found.Select(m => (m.Start, m.Count)));
        var rect = Assert.Single(found[0].Rects);
        Assert.InRange(rect.X, 39, 42);
        Assert.InRange(rect.Width, 36, 42);          // 20포인트 글자 두 개
        Assert.InRange(rect.Y, 75, 90);              // 기준선은 위에서 100
        Assert.InRange(rect.Bottom, 95, 105);
        Assert.True(found[1].Rects[0].X > rect.Right);
    }

    [Fact]
    public async Task Find_RespectsMatchCase()
    {
        using var doc = await Open("Apple apple APPLE");
        Assert.Equal(3, (await doc.FindOnPageAsync(0, "apple", matchCase: false)).Count);
        Assert.Single(await doc.FindOnPageAsync(0, "apple", matchCase: true));
        Assert.Empty(await doc.FindOnPageAsync(0, "바나나", matchCase: false));
    }

    [Fact]
    public async Task PageText_HitTestFindsCharacterAndEmptyArea()
    {
        using var doc = await Open("가나다");
        var text = await doc.GetPageTextAsync(0);

        Assert.Equal(1, text.HitTest(70, 93));       // 둘째 글자 가운데
        Assert.Equal(-1, text.HitTest(200, 300));
        Assert.Equal(2, text.Nearest(350, 93));      // 줄 끝 너머는 마지막 글자
    }
}
