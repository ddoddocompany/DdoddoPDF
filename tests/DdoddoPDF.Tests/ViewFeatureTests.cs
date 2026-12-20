using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

/// <summary>보기 회전(F13)과 링크(F16)의 계산·읽기.</summary>
public class ViewFeatureTests
{
    // ---------- 회전 ----------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    [InlineData(-1, 3)]
    [InlineData(-4, 0)]
    public void Rotation_Normalize(int input, int expected) => Assert.Equal(expected, PageRotation.Normalize(input));

    [Theory]
    [InlineData(0, 200, 100)]
    [InlineData(1, 100, 200)]
    [InlineData(2, 200, 100)]
    [InlineData(3, 100, 200)]
    public void Rotation_DisplaySize_SwapsOnQuarterTurns(int r, double w, double h)
        => Assert.Equal((w, h), PageRotation.DisplaySize(r, 200, 100));

    [Fact]
    public void Rotation_ToDisplay_MovesCorners()
    {
        // 200x100 쪽의 왼쪽 위(0,0)는 90도 돌리면 오른쪽 위, 180도면 오른쪽 아래, 270도면 왼쪽 아래
        Assert.Equal((100.0, 0.0), PageRotation.ToDisplay(1, 200, 100, 0, 0));
        Assert.Equal((200.0, 100.0), PageRotation.ToDisplay(2, 200, 100, 0, 0));
        Assert.Equal((0.0, 200.0), PageRotation.ToDisplay(3, 200, 100, 0, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Rotation_ToPage_IsInverseOfToDisplay(int r)
    {
        var (dx, dy) = PageRotation.ToDisplay(r, 200, 100, 30, 70);
        var (x, y) = PageRotation.ToPage(r, 200, 100, dx, dy);
        Assert.Equal(30, x, 6);
        Assert.Equal(70, y, 6);
    }

    [Fact]
    public async Task Render_Rotated90_MovesTextToTopRightAndSwapsSize()
    {
        // 200x100 쪽의 글자는 왼쪽 위에 있다. 시계 방향 90도 돌리면 100x200 그림의 오른쪽 위로 간다.
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((200, 100))));
        var bmp = await doc.RenderPageAsync(0, 100, 200, null, false, rotation: 1);
        Assert.NotNull(bmp);
        Assert.Equal((100, 200), (bmp.Width, bmp.Height));

        // 원래 글자는 x 40-110, 아래서 40 위(위에서 60)에 있다. 시계 방향이면 (x, y) → (100 - y, x): 가로 34-58, 세로 40-110.
        bool darkRight = false, darkLeft = false, darkLow = false;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.Pixels[y * bmp.Stride + x * 4] < 100)
                {
                    if (x >= 50) darkRight = true;
                    if (x < 25) darkLeft = true;
                    if (y >= 130) darkLow = true;      // 반시계 방향이었다면 세로 90-160 에 놓인다
                }
        Assert.True(darkRight);
        Assert.False(darkLeft);
        Assert.False(darkLow);
    }

    [Fact]
    public async Task Render_RotationDoesNotChangeDocument()
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((200, 100))));
        await doc.RenderPageAsync(0, 100, 200, null, false, rotation: 3);
        Assert.Equal((200.0, 100.0), doc.PageSizes[0]);
    }

    // ---------- 링크 ----------

    [Fact]
    public async Task Links_ReadsInternalAndWebLinks_WithViewCoordinates()
    {
        byte[] pdf = SamplePdf.CreateWithLinks(
            [new(0, 50, 300, 150, 340, Dest: 1), new(0, 50, 200, 150, 240, Uri: "https://example.com/a")],
            (400, 400), (400, 400));
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(pdf));

        var links = await doc.GetPageLinksAsync(0);

        Assert.Equal(2, links.Count);
        var inner = Assert.Single(links, l => l.IsInternal);
        Assert.Equal(1, inner.TargetPage);
        Assert.Null(inner.Uri);
        // PDF 좌표(왼쪽 아래 기준)가 보이는 쪽의 왼쪽 위 기준으로 바뀐다: y = 400 - 340
        Assert.Equal(50, inner.Rect.X, 1);
        Assert.Equal(60, inner.Rect.Y, 1);
        Assert.Equal(100, inner.Rect.Width, 1);
        Assert.Equal(40, inner.Rect.Height, 1);
        var web = Assert.Single(links, l => !l.IsInternal);
        Assert.Equal("https://example.com/a", web.Uri);
        Assert.Empty(await doc.GetPageLinksAsync(1));
    }

    [Fact]
    public void Links_HitTest_FindsLinkUnderPoint()
    {
        PageLink[] links =
        [
            new(new TextRect(10, 10, 50, 20), 2, null),
            new(new TextRect(100, 10, 50, 20), -1, "https://example.com"),
        ];
        Assert.Equal(2, PageLink.HitTest(links, 30, 20)!.TargetPage);
        Assert.Equal("https://example.com", PageLink.HitTest(links, 120, 25)!.Uri);
        Assert.Null(PageLink.HitTest(links, 80, 20));
        Assert.Null(PageLink.HitTest([], 1, 1));
    }

    [Theory]
    [InlineData("http://example.com", true)]
    [InlineData("https://example.com/x?y=1", true)]
    [InlineData("mailto:a@b.com", true)]
    [InlineData("file:///C:/Windows/notepad.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("www.example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Links_IsOpenableUri_AllowsOnlyWebAndMail(string? uri, bool expected)
        => Assert.Equal(expected, PageLink.IsOpenableUri(uri));
}
