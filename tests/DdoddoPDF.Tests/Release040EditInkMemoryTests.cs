using System.Runtime.CompilerServices;
using System.Text;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

/// <summary>v0.4.0: 저장 파일 v2(손글씨·문구 편집), 실행 취소, 편집 내용을 PDF 에 구워 저장, Word 변환.</summary>
public sealed class Release040EditInkMemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-v040-" + Guid.NewGuid().ToString("N"));
    private const string Doc = @"C:\문서\편집 시험.pdf";

    public Release040EditInkMemoryTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    private PdfAnnotationStore Store() => new(Path.Combine(_dir, "ann"));

    private static InkStroke Stroke(int page = 0, string color = MarkStyle.Blue, double width = 6, params NormPoint[] points)
        => InkStroke.Create(page, InkKind.Pen, color, width, points.Length > 0 ? points : [new(0.1, 0.8), new(0.9, 0.8)]);

    // ---------- 저장 파일 ----------

    [Fact]
    public void Version1File_LoadsAsBefore()
    {
        var store = Store();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePathFor(Doc))!);
        File.WriteAllText(store.FilePathFor(Doc), """
            { "Version": 1, "Source": "편집 시험.pdf", "Annotations": [
              { "Id": "a", "Page": 2, "Color": "Pink", "Memo": "예전 메모", "Rects": [ { "X": 0.1, "Y": 0.2, "Width": 0.3, "Height": 0.05 } ] } ] }
            """);

        var marks = store.LoadMarks(Doc);

        var a = Assert.Single(marks.Annotations);
        Assert.Equal(("a", 2, HighlightColor.Pink, "예전 메모"), (a.Id, a.Page, a.Color, a.Memo));
        Assert.Empty(marks.Ink);
        Assert.Empty(marks.Texts);
        Assert.False(File.Exists(store.FilePathFor(Doc) + ".bad"));
    }

    [Fact]
    public void Version2_RoundTripsInkAndTextEdits()
    {
        var store = Store();
        var ink = InkStroke.Create(1, InkKind.Highlighter, MarkStyle.Yellow, 12, [new(0.1, 0.2), new(0.123456789, 0.3)]);
        var replace = TextOverlayEdit.Create(0, TextEditKind.Replace, new NormRect(0.1, 0.1, 0.4, 0.05), "고친 \"문구\"\n둘째 줄", 14, MarkStyle.Black, "#FFF8E1");
        var add = TextOverlayEdit.Create(2, TextEditKind.Add, new NormRect(0.5, 0.5, 0.2, 0.05), "덧쓴 글", 11, MarkStyle.Red, null);

        store.SaveMarks(Doc, new PageMarks([], [ink], [replace, add]));
        var loaded = store.LoadMarks(Doc);

        var s = Assert.Single(loaded.Ink);
        Assert.Equal((ink.Id, 1, InkKind.Highlighter, MarkStyle.Yellow, 12d, MarkStyle.HighlighterOpacity), (s.Id, s.Page, s.Kind, s.Color, s.Width, s.Opacity));
        Assert.Equal([new NormPoint(0.1, 0.2), new NormPoint(0.12346, 0.3)], s.Points);
        Assert.Equal([replace, add], loaded.Texts);
        string json = File.ReadAllText(store.FilePathFor(Doc));
        Assert.Contains("\"Version\":2", json);
        Assert.Contains("\"Highlighter\"", json);
    }

    [Fact]
    public void SavingHighlightsOnly_KeepsInkAndEmptyMarksDeleteTheFile()
    {
        var store = Store();
        store.SaveMarks(Doc, new PageMarks([], [Stroke()], []));

        store.Save(Doc, [PdfAnnotation.Create(0, HighlightColor.Green, null, [new NormRect(0.1, 0.1, 0.2, 0.1)])]);
        Assert.Single(store.LoadMarks(Doc).Ink);
        Assert.Single(store.Load(Doc));

        store.Save(Doc, []);
        Assert.Single(store.LoadMarks(Doc).Ink);
        store.SaveMarks(Doc, PageMarks.Empty);
        Assert.False(File.Exists(store.FilePathFor(Doc)));
    }

    [Fact]
    public void Version2_DropsBrokenItemsAndKeepsTheRest()
    {
        var store = Store();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePathFor(Doc))!);
        File.WriteAllText(store.FilePathFor(Doc), """
            { "Version": 2,
              "InkStrokes": [
                { "Id": "odd", "Page": 0, "Kind": "Pen", "Color": "#000000", "Width": 2, "Opacity": 1, "Points": [0.1] },
                { "Id": "neg", "Page": -1, "Kind": "Pen", "Color": "#000000", "Width": 2, "Opacity": 1, "Points": [0.1, 0.1] },
                { "Id": "ok", "Page": 0, "Kind": "Pen", "Color": "red", "Width": 999, "Opacity": 7, "Points": [-1, 0.5, 2, 0.5] } ],
              "TextEdits": [
                { "Id": "empty", "Page": 0, "Kind": "Add", "Box": { "X": 0.1, "Y": 0.1, "Width": 0.1, "Height": 0.1 }, "Text": " ", "FontSize": 10, "Color": "#000000" },
                { "Id": "ok", "Page": 0, "Kind": "Replace", "Box": { "X": 0.9, "Y": 0.1, "Width": 0.5, "Height": 0.1 }, "Text": "", "FontSize": 1, "Color": "x", "Background": "y" } ] }
            """);

        var marks = store.LoadMarks(Doc);

        var s = Assert.Single(marks.Ink);
        Assert.Equal((MarkStyle.Black, InkStroke.MaxWidth, 1d), (s.Color, s.Width, s.Opacity));
        Assert.Equal([new NormPoint(0, 0.5), new NormPoint(1, 0.5)], s.Points);
        var t = Assert.Single(marks.Texts);
        Assert.Equal((TextOverlayEdit.MinFontSize, MarkStyle.Black, MarkStyle.White), (t.FontSize, t.Color, t.Background));
        Assert.Equal(0.1, t.Box.Width, 9);
    }

    [Fact]
    public void MaximumInk_StaysUnderTheReadLimit()
    {
        var store = Store();
        var points = Enumerable.Range(0, 4000).Select(i => new NormPoint(0.123456, 0.654321)).ToArray();
        var strokes = Enumerable.Range(0, 200).Select(_ => InkStroke.Create(0, InkKind.Pen, MarkStyle.Black, 2, points)).ToArray();

        store.SaveMarks(Doc, new PageMarks([], strokes, []));

        Assert.True(new FileInfo(store.FilePathFor(Doc)).Length < 20L * 1024 * 1024);
        Assert.Equal(125, store.LoadMarks(Doc).Ink.Count);          // 점 50만 개 상한
    }

    [Fact]
    public void History_UndoRedoAndNewChangeClearsRedo()
    {
        var history = new EditHistory<string>(limit: 2);
        history.Push("a");
        history.Push("b");
        history.Push("c");                                          // "a" 는 상한을 넘어 버려진다

        Assert.Equal("c", history.Undo("d"));
        Assert.Equal("d", history.Redo("c"));
        Assert.Equal("c", history.Undo("d"));
        Assert.Equal("b", history.Undo("c"));
        Assert.Null(history.Undo("b"));
        history.Push("b");
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Stroke_HitUsesDistanceToSegments()
    {
        var s = Stroke(points: [new(0.1, 0.5), new(0.9, 0.5)], width: 4);
        Assert.True(s.Hit(200, 204, 400, 400, 2.5));                // 선에서 4pt: 굵기 절반 2 + 여유 2.5
        Assert.False(s.Hit(200, 206, 400, 400, 2.5));
        Assert.False(s.Hit(10, 200, 400, 400, 2));                  // 선분 끝 바깥
    }

    // ---------- PDF 에 저장 ----------

    /// <summary>MediaBox·CropBox·Rotate 를 정할 수 있는 한 쪽짜리 빈 PDF 를 pages 장 만든다.</summary>
    private static byte[] Geometry(string pageExtras, int pages = 1)
    {
        var objs = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "" };
        var kids = new List<string>();
        for (int i = 0; i < pages; i++)
        {
            kids.Add($"{objs.Count + 1} 0 R");
            objs.Add($"<< /Type /Page /Parent 2 0 R /Contents {objs.Count + 2} 0 R {pageExtras} >>");
            const string content = "0 0 0 rg 0 0 1 1 re f";
            objs.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        objs[1] = $"<< /Type /Pages /Count {pages} /Kids [{string.Join(" ", kids)}] >>";
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objs.Count; i++) { offsets.Add(sb.Length); sb.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n"); }
        int xref = sb.Length;
        sb.Append($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private string Write(byte[] data, string name = "원본.pdf")
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private sealed record Image(int Width, int Height, byte[] Data, int Stride)
    {
        public (int R, int G, int B) At(double nx, double ny)
        {
            int o = (int)(ny * Height) * Stride + (int)(nx * Width) * 4;
            return (Data[o + 2], Data[o + 1], Data[o]);
        }

        public int DarkPixels(double x0, double y0, double x1, double y1)
        {
            int n = 0;
            for (int y = (int)(y0 * Height); y < (int)(y1 * Height); y++)
                for (int x = (int)(x0 * Width); x < (int)(x1 * Width); x++)
                    if (Data[y * Stride + x * 4] < 128 && Data[y * Stride + x * 4 + 1] < 128 && Data[y * Stride + x * 4 + 2] < 128) n++;
            return n;
        }
    }

    private static async Task<(Image Image, double Width, double Height, int Pages)> RenderAsync(string path, int page = 0)
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, path);
        var (w, h) = doc.PageSizes[page];
        int pw = (int)Math.Round(w * 2), ph = (int)Math.Round(h * 2);
        using var bmp = await doc.RenderPageAsync(page, pw, ph);
        return (new Image(pw, ph, bmp.Pixels.AsSpan(0, bmp.Stride * ph).ToArray(), bmp.Stride), w, h, doc.PageCount);
    }

    private static PageMarks Marks() => new(
        [PdfAnnotation.Create(0, HighlightColor.Green, null, [new NormRect(0.6, 0.6, 0.3, 0.08)])],
        [Stroke(width: 8)],
        [
            TextOverlayEdit.Create(0, TextEditKind.Replace, new NormRect(0.1, 0.1, 0.5, 0.15), "", 12, MarkStyle.Black, MarkStyle.Red),
            TextOverlayEdit.Create(0, TextEditKind.Add, new NormRect(0.1, 0.35, 0.5, 0.15), "한글 덧쓰기 시험", 24, MarkStyle.Black, null),
        ]);

    [Theory]
    [InlineData("/MediaBox [0 0 400 600]", 400, 600)]
    [InlineData("/MediaBox [0 0 400 600] /Rotate 90", 600, 400)]
    [InlineData("/MediaBox [0 0 400 600] /Rotate 180", 400, 600)]
    [InlineData("/MediaBox [0 0 400 600] /Rotate 270", 600, 400)]
    [InlineData("/MediaBox [50 100 450 700]", 400, 600)]
    [InlineData("/MediaBox [0 0 500 700] /CropBox [40 60 440 660]", 400, 600)]
    [InlineData("/MediaBox [0 0 500 700] /CropBox [40 60 440 660] /Rotate 90", 600, 400)]
    [InlineData("/MediaBox [-20 -30 380 570] /Rotate 270", 600, 400)]
    public async Task Export_PutsMarksWhereTheyWereDrawnOnEveryPageGeometry(string extras, int width, int height)
    {
        string source = Write(Geometry(extras));
        string target = Path.Combine(_dir, "결과 저장.pdf");
        byte[] before = File.ReadAllBytes(source);

        await PdfEditExporter.ExportAsync(RenderQueue.Shared, source, target, Marks());

        var (image, w, h, pages) = await RenderAsync(target);
        Assert.Equal((1, (double)width, (double)height), (pages, w, h));
        Assert.Equal((229, 57, 53), image.At(0.35, 0.17));                  // 덮은 네모(빨강)
        Assert.Equal((30, 102, 208), image.At(0.5, 0.8));                   // 펜 획(파랑)
        Assert.Equal((255, 255, 255), image.At(0.5, 0.75));
        var green = image.At(0.75, 0.64);                                    // 형광펜은 비쳐 보인다
        Assert.True(green.G > green.R && green.R > 92 && green.B < 220, $"{green}");
        Assert.True(image.DarkPixels(0.1, 0.35, 0.6, 0.5) > 200, "한글 글자가 제자리에 없다");
        Assert.Equal(0, image.DarkPixels(0.65, 0.3, 0.95, 0.55));
        Assert.Equal(before, File.ReadAllBytes(source));                     // 원본은 그대로
        Assert.Empty(Directory.GetFiles(_dir, "*.ddoddo-tmp"));
    }

    [Fact]
    public async Task Export_KeepsTextAndPageCountOfTheOriginal()
    {
        string source = Write(SamplePdf.Create((300, 400), (500, 300), (300, 400)));
        string target = Path.Combine(_dir, "결과.pdf");

        await PdfEditExporter.ExportAsync(RenderQueue.Shared, source, target,
            new PageMarks([], [Stroke(page: 1), Stroke(page: 99)], [TextOverlayEdit.Create(2, TextEditKind.Add, new NormRect(0.1, 0.5, 0.5, 0.1), "덧글", 12, MarkStyle.Black, null)]));

        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, target);
        Assert.Equal(3, doc.PageCount);
        Assert.Equal((500d, 300d), doc.PageSizes[1]);
        Assert.Contains("Page 2", await doc.GetTextAsync(1, 0, int.MaxValue));
        string third = await doc.GetTextAsync(2, 0, int.MaxValue);
        Assert.Contains("Page 3", third);
        Assert.Contains("덧글", third);                                        // 덧쓴 글은 찾고 복사할 수 있다
    }

    [Fact]
    public async Task Export_OverTheOpenOriginalReplacesItAfterClosing()
    {
        string source = Write(SamplePdf.Create((300, 400)));
        var open = await PdfDocument.OpenAsync(RenderQueue.Shared, source);
        bool closed = false;

        await PdfEditExporter.ExportAsync(RenderQueue.Shared, source, source, new PageMarks([], [Stroke(width: 10)], []),
            beforeReplace: () => { open.Dispose(); closed = true; return Task.CompletedTask; });

        Assert.True(closed);
        var (image, _, _, _) = await RenderAsync(source);
        Assert.Equal((30, 102, 208), image.At(0.5, 0.8));
        Assert.Empty(Directory.GetFiles(_dir, "*.ddoddo-tmp"));
    }

    [Fact]
    public async Task Export_BrokenSourceFailsWithoutTouchingTheTarget()
    {
        string source = Write(Encoding.ASCII.GetBytes("%PDF-1.4\n깨진 파일"));
        string target = Write([1, 2, 3], "있던 파일.pdf");

        await Assert.ThrowsAnyAsync<Exception>(() => PdfEditExporter.ExportAsync(RenderQueue.Shared, source, target, Marks()));

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(target));
        Assert.Empty(Directory.GetFiles(_dir, "*.ddoddo-tmp"));
    }

    // ---------- 버전·라이선스 ----------

    [Fact]
    public void PdfSharp_StaysOnTheLastMitVersion_AndIsListedInNotices()
    {
        string root = RepositoryRoot();
        Assert.Contains("<PackageReference Include=\"PDFsharp\" Version=\"[6.2.4]\" />",
            File.ReadAllText(Path.Combine(root, "src", "DdoddoPDF.Core", "DdoddoPDF.Core.csproj")));
        Assert.Contains("PDFsharp 6.2.4", File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.txt")));
        Assert.Contains("<Version>0.4.0</Version>", File.ReadAllText(Path.Combine(root, "Directory.Build.props")));
    }

    private static string RepositoryRoot([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
