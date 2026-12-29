using System.Runtime.CompilerServices;
using System.Text;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

/// <summary>v0.3.0: 두 쪽 짝짓기, 문서 정보, 그림 내보내기 크기·부분 렌더, 책갈피 저장.</summary>
public sealed class Release030CoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DdoddoPDF.Tests", Guid.NewGuid().ToString("N"));
    private const string Doc = @"C:\문서\책.pdf";

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private PdfBookmarkStore Store() => new(Path.Combine(_directory, "bookmarks"));

    // ---------- 두 쪽 짝짓기 ----------

    private static string Rows(SpreadLayout layout) => string.Join(" ", Enumerable.Range(0, layout.RowCount).Select(r =>
        layout.PagesInRow(r) == 1 ? $"{layout.FirstPage(r) + 1}" : $"{layout.FirstPage(r) + 1}-{layout.LastPage(r) + 1}"));

    [Theory]
    [InlineData(0, true, "")]
    [InlineData(1, true, "1")]
    [InlineData(2, true, "1 2")]
    [InlineData(5, true, "1 2-3 4-5")]
    [InlineData(6, true, "1 2-3 4-5 6")]
    [InlineData(1, false, "1")]
    [InlineData(5, false, "1-2 3-4 5")]
    [InlineData(6, false, "1-2 3-4 5-6")]
    public void Spread_PairsPages(int pages, bool cover, string expected)
        => Assert.Equal(expected, Rows(new SpreadLayout(pages, TwoPage: true, cover)));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Spread_RowOfCoversEveryPageExactlyOnce(bool two, bool cover)
    {
        for (int n = 1; n <= 9; n++)
        {
            var layout = new SpreadLayout(n, two, cover);
            var pages = Enumerable.Range(0, layout.RowCount)
                .SelectMany(r => Enumerable.Range(layout.FirstPage(r), layout.PagesInRow(r)).Select(p => (p, r))).ToList();

            Assert.Equal(Enumerable.Range(0, n), pages.Select(x => x.p));
            Assert.All(pages, x => Assert.Equal(x.r, layout.RowOf(x.p)));
        }
    }

    [Fact]
    public void Spread_SinglePageModeIsOnePagePerRow()
        => Assert.Equal("1 2 3", Rows(new SpreadLayout(3, TwoPage: false, ShowCover: true)));

    // ---------- 설정 ----------

    [Fact]
    public void Settings_TwoPageViewRoundTripsAndCoverDefaultsOn()
    {
        var store = new AppSettingsStore(Path.Combine(_directory, "settings.json"));
        Assert.True(store.Load().TwoPageShowCover);

        store.Save(new AppSettings { DefaultView = DefaultViewMode.TwoPage, TwoPageShowCover = false });

        var loaded = store.Load();
        Assert.Equal(DefaultViewMode.TwoPage, loaded.DefaultView);
        Assert.False(loaded.TwoPageShowCover);
    }

    // ---------- 문서 정보 ----------

    /// <summary>한 쪽짜리 PDF 에 Info 사전을 붙인다. 한글은 UTF-16BE 16진 문자열.</summary>
    private static byte[] WithInfo(params (string Key, string Value)[] entries)
    {
        static string Hex(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";
        string text = Encoding.ASCII.GetString(SamplePdf.Create((300, 400)));
        // 상호 참조표를 다시 만들 필요 없이, 새 객체와 그 위치를 덧붙이는 증분 갱신을 쓴다.
        int size = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"/Size (\d+)").Groups[1].Value);
        int prev = int.Parse(System.Text.RegularExpressions.Regex.Match(text, @"startxref\n(\d+)").Groups[1].Value);
        var sb = new StringBuilder(text);
        int offset = sb.Length;
        sb.Append($"{size} 0 obj\n<< {string.Join(" ", entries.Select(e => $"/{e.Key} {Hex(e.Value)}"))} >>\nendobj\n");
        int xref = sb.Length;
        sb.Append($"xref\n{size} 1\n{offset:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {size + 1} /Root 1 0 R /Info {size} 0 R /Prev {prev} >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    [Fact]
    public async Task Metadata_ReadsInfoDictionaryAndVersion()
    {
        var data = WithInfo(("Title", "한글 제목"), ("Author", "지은이"), ("Subject", "주제"), ("Keywords", "하나, 둘"),
            ("Creator", "워드"), ("Producer", "PDF 변환기"));
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(data));

        var meta = await doc.GetMetadataAsync();

        Assert.Equal(new PdfMetadata("한글 제목", "지은이", "주제", "하나, 둘", "워드", "PDF 변환기", "1.4"), meta);
    }

    [Fact]
    public async Task Metadata_MissingEntriesAreEmpty()
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((300, 400))));

        var meta = await doc.GetMetadataAsync();

        Assert.Equal(new PdfMetadata("", "", "", "", "", "", "1.4"), meta);
    }

    [Theory]
    [InlineData(17, "1.7")]
    [InlineData(20, "2.0")]
    [InlineData(14, "1.4")]
    [InlineData(0, "")]
    [InlineData(100, "")]
    public void FileVersion_IsFormatted(int number, string expected) => Assert.Equal(expected, PdfMetadata.FormatVersion(number));

    // ---------- 그림 내보내기 ----------

    [Fact]
    public void PagePixelSize_Uses200DpiAndRespectsLimits()
    {
        Assert.Equal((1653, 2338), ImageExport.PagePixelSize(595.276, 841.89));      // A4

        var (w, h) = ImageExport.PagePixelSize(2384, 3370);                          // A0
        Assert.True((long)w * h <= ImageExport.MaxPixels);
        Assert.InRange((double)w / h, 0.70, 0.715);

        var (lw, lh) = ImageExport.PagePixelSize(14400, 100);                        // 아주 긴 띠
        Assert.True(lw <= ImageExport.MaxSide);
        Assert.True(lh >= 1);
    }

    [Theory]
    [InlineData(0, 10, 1)]
    [InlineData(10, 0, 1)]
    [InlineData(10, 10, 0)]
    public void LimitScale_RejectsEmptyInput(double w, double h, double scale) => Assert.Equal(0, ImageExport.LimitScale(w, h, scale));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task RenderRegion_MatchesTheSameAreaOfTheWholePage(int rotation)
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((200, 300))));
        var (w, h) = rotation % 2 == 0 ? (400, 600) : (600, 400);

        using var whole = await doc.RenderRegionAsync(0, w, h, 0, 0, w, h, rotation);
        using var part = await doc.RenderRegionAsync(0, w, h, 40, 30, 320, 350, rotation);

        Assert.Equal((320, 350), (part.Width, part.Height));
        int different = 0, dark = 0;
        for (int y = 0; y < part.Height; y++)
            for (int x = 0; x < part.Width; x++)
            {
                int a = part.Pixels[y * part.Stride + x * 4];
                int b = whole.Pixels[(y + 30) * whole.Stride + (x + 40) * 4];
                if (Math.Abs(a - b) > 8) different++;
                if (b < 128) dark++;
            }
        Assert.True(different <= part.Width * part.Height / 1000, $"다른 화소 {different}");
        // 네 방향 가운데 잘라 낸 곳에 글자가 걸리지 않는 경우가 있어, 글자 확인은 회전 없는 경우만 한다.
        if (rotation == 0) Assert.True(dark > 0);
    }

    [Fact]
    public async Task RenderRegion_RejectsEmptySize()
    {
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((200, 300))));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => doc.RenderRegionAsync(0, 100, 100, 0, 0, 0, 10));
    }

    // ---------- 책갈피 ----------

    [Fact]
    public void Bookmarks_ToggleAddsSortedWithoutDuplicatesAndRemoves()
    {
        IReadOnlyList<PdfBookmark> list = [];
        list = PdfBookmarkStore.Toggle(list, 4);
        list = PdfBookmarkStore.Toggle(list, 1);

        Assert.Equal([1, 4], list.Select(b => b.Page));
        Assert.Equal("2쪽", list[0].Title);

        list = PdfBookmarkStore.Toggle(list, 4);
        Assert.Equal([1], list.Select(b => b.Page));
    }

    [Fact]
    public void Bookmarks_RenameCleansTitle()
    {
        var list = PdfBookmarkStore.Toggle([], 2);

        Assert.Equal("둘째 줄 합침", PdfBookmarkStore.Rename(list, 2, "  둘째 줄\r\n합침 ")[0].Title);
        Assert.Equal("3쪽", PdfBookmarkStore.Rename(list, 2, "   ")[0].Title);
        Assert.Equal(PdfBookmark.MaxTitleLength, PdfBookmarkStore.Rename(list, 2, new string('가', 500))[0].Title.Length);
    }

    [Fact]
    public void Bookmarks_RoundTripPerDocumentAndDeleteFileWhenEmpty()
    {
        var store = Store();
        var saved = PdfBookmarkStore.Rename(PdfBookmarkStore.Toggle(PdfBookmarkStore.Toggle([], 7), 0), 7, "참고 문헌");

        store.Save(Doc, saved);

        Assert.Equal(saved, store.Load(Doc));
        Assert.Equal(saved, store.Load(Doc.ToUpperInvariant()));            // 경로 대소문자는 무시
        Assert.Empty(store.Load(@"C:\문서\다른 책.pdf"));

        store.Save(Doc, []);
        Assert.False(File.Exists(store.FilePathFor(Doc)));
    }

    [Fact]
    public void Bookmarks_SkipBrokenEntriesAndDuplicates()
    {
        var store = Store();
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePathFor(Doc))!);
        File.WriteAllText(store.FilePathFor(Doc), """
            {"Bookmarks":[
              {"Page":3,"Title":"먼저"}, {"Page":3,"Title":"나중"}, {"Page":-1,"Title":"음수"},
              {"Title":"쪽 없음"}, {"Page":"x"}, 5, null, {"Page":1}
            ]}
            """);

        var loaded = store.Load(Doc);

        Assert.Equal([1, 3], loaded.Select(b => b.Page));
        Assert.Equal(["2쪽", "먼저"], loaded.Select(b => b.Title));
    }

    [Fact]
    public void Bookmarks_CorruptFileIsSetAside()
    {
        var store = Store();
        string file = store.FilePathFor(Doc);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{broken");

        Assert.Empty(store.Load(Doc));
        Assert.True(File.Exists(file + ".bad"));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Version_Is030()
        => Assert.Contains("<Version>0.3.0</Version>", File.ReadAllText(Path.Combine(RepositoryRoot(), "Directory.Build.props")));

    private static string RepositoryRoot([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
