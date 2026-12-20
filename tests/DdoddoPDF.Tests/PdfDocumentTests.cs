using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public class PdfDocumentTests
{
    [Fact]
    public async Task Open_ReadsPageCountAndSizes_KoreanPath()
    {
        string path = SamplePdf.WriteTemp(SamplePdf.Create((612, 792), (300, 400)));
        var queue = RenderQueue.Shared;
        using var doc = await PdfDocument.OpenAsync(queue, path);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal((612.0, 792.0), doc.PageSizes[0]);
        Assert.Equal((300.0, 400.0), doc.PageSizes[1]);
    }

    [Fact]
    public async Task Outline_ReadsKoreanTitlesPagesAndChildren()
    {
        byte[] pdf = SamplePdf.CreateWithOutline(
            [new("1장 시작", 0, new SamplePdf.Mark("1.1 둘째 쪽", 1)), new("링크 없음", -1)],
            (612, 792), (612, 792));
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(pdf));

        var outline = await doc.GetOutlineAsync();

        Assert.Equal(["1장 시작", "링크 없음"], outline.Select(n => n.Title));
        Assert.Equal(0, outline[0].PageIndex);
        Assert.True(outline[0].IsExpanded);
        Assert.Equal("1.1 둘째 쪽", Assert.Single(outline[0].Children).Title);
        Assert.Equal(1, outline[0].Children[0].PageIndex);
        Assert.Equal(-1, outline[1].PageIndex);
    }

    [Fact]
    public async Task Outline_EmptyWhenDocumentHasNone()
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((200, 200))));
        Assert.Empty(await doc.GetOutlineAsync());
    }

    [Fact]
    public async Task Render_ProducesWhiteBackgroundWithDarkText()
    {
        string path = SamplePdf.WriteTemp(SamplePdf.Create((200, 100)));
        var queue = RenderQueue.Shared;
        using var doc = await PdfDocument.OpenAsync(queue, path);
        var bmp = await doc.RenderPageAsync(0, 400, 200);
        Assert.Equal(400, bmp.Width);
        Assert.Equal(200, bmp.Height);
        Assert.Equal(255, bmp.Pixels[bmp.Stride * 199 + 4 * 399]);       // 오른쪽 아래는 흰색
        bool hasDark = false;
        for (int y = 0; y < bmp.Height && !hasDark; y++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.Pixels[y * bmp.Stride + x * 4] < 100) { hasDark = true; break; }
        Assert.True(hasDark);                                              // 글자가 그려졌다
    }

    [Fact]
    public async Task Open_NotAPdf_Throws()
    {
        string path = SamplePdf.WriteTemp("not a pdf"u8.ToArray());
        var queue = RenderQueue.Shared;
        await Assert.ThrowsAsync<PdfException>(() => PdfDocument.OpenAsync(queue, path));
    }
}

public class RenderSkipTests
{
    [Fact]
    public async Task Render_NotWanted_ReturnsNull()
    {
        string path = SamplePdf.WriteTemp(SamplePdf.Create((200, 100)));
        var queue = RenderQueue.Shared;
        using var doc = await PdfDocument.OpenAsync(queue, path);
        Assert.Null(await doc.RenderPageAsync(0, 100, 50, () => false));
        Assert.NotNull(await doc.RenderPageAsync(0, 100, 50, () => true));
    }
}
