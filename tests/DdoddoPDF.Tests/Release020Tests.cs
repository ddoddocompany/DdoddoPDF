using System.Text.Json;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class MarkdownRelativeLinkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-md-" + Guid.NewGuid().ToString("N"));

    public MarkdownRelativeLinkTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "docs"));
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "docs", "guide.md"), "# guide");
        File.WriteAllText(Path.Combine(_dir, "notes.md"), "# notes");
        File.WriteAllText(Path.Combine(_dir, "README.md"), "# readme");
        File.WriteAllText(Path.Combine(_dir, "한글 문서.markdown"), "# 한글");
        Directory.CreateDirectory(Path.Combine(_dir, "folder.md"));   // 이름만 .md 인 폴더
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("docs/guide.md", @"docs\guide.md")]
    [InlineData("./notes.md", @".\notes.md")]
    [InlineData("../README.md", @"..\README.md")]
    [InlineData("docs/guide.md#intro", @"docs\guide.md")]
    [InlineData("docs/guide.md?x=1", @"docs\guide.md")]
    [InlineData("docs\\guide.MD", @"docs\guide.MD")]
    [InlineData("%ED%95%9C%EA%B8%80%20%EB%AC%B8%EC%84%9C.markdown", @"한글 문서.markdown")]
    public void Accepts_relative_markdown_paths(string url, string expected)
    {
        Assert.True(MarkdownLinks.TryGetRelativeMarkdownPath(url, out var rel));
        Assert.Equal(expected, rel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("file:///C:/secret.md")]
    [InlineData("FILE:notes.md")]
    [InlineData("javascript:alert(1)//x.md")]
    [InlineData("data:text/plain,x.md")]
    [InlineData("https://example.com/readme.md")]
    [InlineData("mailto:a@b.md")]
    [InlineData(@"C:\Users\me\x.md")]
    [InlineData("C:/Users/me/x.md")]
    [InlineData("/etc/passwd.md")]
    [InlineData(@"\rooted.md")]
    [InlineData(@"\\server\share\x.md")]
    [InlineData("//server/share/x.md")]
    [InlineData("notes.md:stream")]
    [InlineData("docs/guide.txt")]
    [InlineData("docs/guide.pdf")]
    [InlineData("docs/")]
    [InlineData("#only-fragment")]
    [InlineData("a\u0000b.md")]
    [InlineData("a%00b.md")]
    [InlineData("a%3Ab.md")]
    [InlineData("a%3Fb.md")]
    [InlineData("a*b.md")]
    [InlineData("a|b.md")]
    public void Rejects_unsafe_or_non_markdown(string? url)
    {
        Assert.False(MarkdownLinks.TryGetRelativeMarkdownPath(url, out var rel));
        Assert.Equal("", rel);
    }

    [Fact]
    public void Resolves_only_existing_files()
    {
        string docs = Path.Combine(_dir, "docs");
        Assert.True(MarkdownLinks.TryResolve(_dir, "docs/guide.md", out var a));
        Assert.Equal(Path.Combine(_dir, "docs", "guide.md"), a);
        Assert.True(MarkdownLinks.TryResolve(_dir, "./notes.md", out var b));
        Assert.Equal(Path.Combine(_dir, "notes.md"), b);
        Assert.True(MarkdownLinks.TryResolve(docs, "../README.md", out var c));
        Assert.Equal(Path.Combine(_dir, "README.md"), c);
        Assert.True(MarkdownLinks.TryResolve(_dir, "한글%20문서.markdown", out var d));
        Assert.Equal(Path.Combine(_dir, "한글 문서.markdown"), d);

        Assert.False(MarkdownLinks.TryResolve(_dir, "docs/missing.md", out var none));
        Assert.Equal("", none);
        Assert.False(MarkdownLinks.TryResolve(_dir, "folder.md", out _));          // 폴더는 거절
        Assert.False(MarkdownLinks.TryResolve(_dir, "file:///" + a.Replace('\\', '/'), out _));
        Assert.False(MarkdownLinks.TryResolve(_dir, a, out _));                    // 절대 경로
        Assert.False(MarkdownLinks.TryResolve("", "notes.md", out _));
    }

    [Fact]
    public void Parser_keeps_relative_link_as_unsafe_for_web_but_viewer_can_route_it()
    {
        var doc = MarkdownParser.Parse("[가이드](docs/guide.md) [웹](https://example.com) [파일](file:///x.md)");
        var links = ((MdParagraph)doc.Blocks[0]).Inlines.OfType<MdLink>().ToArray();
        Assert.Equal(3, links.Length);
        Assert.False(links[0].IsSafe);                                              // 웹으로는 열지 않는다
        Assert.True(MarkdownLinks.TryGetRelativeMarkdownPath(links[0].Url, out _)); // 상대 .md 는 새 탭으로 연다
        Assert.True(links[1].IsSafe);
        Assert.False(links[2].IsSafe);
        Assert.False(MarkdownLinks.TryGetRelativeMarkdownPath(links[2].Url, out _));
    }
}

public sealed class PdfAnnotationStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-ann-" + Guid.NewGuid().ToString("N"));
    private readonly PdfAnnotationStore _store;
    private const string Pdf = @"C:\문서\Sample Book.pdf";

    public PdfAnnotationStoreTests() => _store = new PdfAnnotationStore(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static PdfAnnotation Sample(int page = 2, HighlightColor color = HighlightColor.Green, string memo = "중요")
        => PdfAnnotation.Create(page, color, memo, [new NormRect(0.1, 0.2, 0.5, 0.03), new NormRect(0.1, 0.24, 0.3, 0.03)]);

    [Fact]
    public void Missing_file_loads_as_empty()
        => Assert.Empty(_store.Load(Pdf));

    [Fact]
    public void Save_then_load_round_trips()
    {
        var a = Sample();
        var b = Sample(0, HighlightColor.Pink, "");
        _store.Save(Pdf, [a, b]);

        var loaded = _store.Load(Pdf);
        Assert.Equal(2, loaded.Count);
        Assert.Equal(a.Id, loaded[0].Id);
        Assert.Equal(2, loaded[0].Page);
        Assert.Equal(HighlightColor.Green, loaded[0].Color);
        Assert.Equal("중요", loaded[0].Memo);
        Assert.Equal(2, loaded[0].Rects.Count);
        Assert.Equal(0.1, loaded[0].Rects[0].X, 9);
        Assert.Equal(0.5, loaded[0].Rects[0].Width, 9);
        Assert.Equal(HighlightColor.Pink, loaded[1].Color);
        Assert.Equal("", loaded[1].Memo);
    }

    [Fact]
    public void Stored_file_lives_under_hashed_name_and_keeps_color_as_text()
    {
        _store.Save(Pdf, [Sample()]);
        string file = _store.FilePathFor(Pdf);
        Assert.Equal(_dir, Path.GetDirectoryName(file));
        Assert.Matches("^[0-9a-f]{32}\\.json$", Path.GetFileName(file));
        Assert.Contains("\"Green\"", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void Hash_ignores_case_and_differs_by_path()
    {
        Assert.Equal(PdfAnnotationStore.HashPath(@"C:\A\b.pdf"), PdfAnnotationStore.HashPath(@"c:\a\B.PDF"));
        Assert.NotEqual(PdfAnnotationStore.HashPath(@"C:\A\b.pdf"), PdfAnnotationStore.HashPath(@"C:\A\c.pdf"));
        _store.Save(@"C:\A\b.pdf", [Sample()]);
        Assert.Empty(_store.Load(@"C:\A\c.pdf"));
        Assert.Single(_store.Load(@"c:\a\B.PDF"));
    }

    [Fact]
    public void Saving_overwrites_and_saving_empty_deletes_the_file()
    {
        _store.Save(Pdf, [Sample(), Sample(1)]);
        _store.Save(Pdf, [Sample(5)]);
        var loaded = _store.Load(Pdf);
        Assert.Single(loaded);
        Assert.Equal(5, loaded[0].Page);

        _store.Save(Pdf, []);
        Assert.False(File.Exists(_store.FilePathFor(Pdf)));
        Assert.Empty(_store.Load(Pdf));
        _store.Save(Pdf, []);   // 없는 파일을 또 지워도 예외 없음
    }

    [Fact]
    public void Delete_removes_the_file()
    {
        _store.Save(Pdf, [Sample()]);
        _store.Delete(Pdf);
        Assert.False(File.Exists(_store.FilePathFor(Pdf)));
        _store.Delete(Pdf);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"Annotations\": \"oops\"}")]
    [InlineData("\u0000\u0001\u0002")]
    public void Corrupt_file_recovers_to_empty_and_is_kept_aside(string content)
    {
        Directory.CreateDirectory(_dir);
        string file = _store.FilePathFor(Pdf);
        File.WriteAllText(file, content);

        Assert.Empty(_store.Load(Pdf));                       // 예외 없이 빈 목록
        if (content != "")                                    // 깨진 내용은 .bad 로 치워 둔다
        {
            Assert.False(File.Exists(file));
            Assert.True(File.Exists(file + ".bad"));
        }

        // 복구 뒤에는 정상적으로 다시 저장·읽기가 된다.
        _store.Save(Pdf, [Sample()]);
        Assert.Single(_store.Load(Pdf));
    }

    [Fact]
    public void Out_of_range_values_are_fixed_or_dropped_on_load()
    {
        Directory.CreateDirectory(_dir);
        string json = """
        {
          "Version": 1,
          "Annotations": [
            { "Id": "ok", "Page": 1, "Color": "Pink", "Memo": "m", "Rects": [ { "X": -0.5, "Y": 0.9, "Width": 3.0, "Height": 0.5 } ] },
            { "Id": "negpage", "Page": -1, "Color": "Yellow", "Memo": "", "Rects": [ { "X": 0.1, "Y": 0.1, "Width": 0.1, "Height": 0.1 } ] },
            { "Id": "norects", "Page": 0, "Color": "Yellow", "Memo": "", "Rects": [] },
            { "Id": "zero", "Page": 0, "Color": "Yellow", "Memo": "", "Rects": [ { "X": 0.1, "Y": 0.1, "Width": 0, "Height": 0.1 } ] },
            { "Id": "outside", "Page": 0, "Color": "Yellow", "Memo": "", "Rects": [ { "X": 2.0, "Y": 0.1, "Width": 0.1, "Height": 0.1 } ] },
            { "Id": "ok", "Page": 3, "Color": "Blue", "Memo": null, "Rects": [ { "X": 0.2, "Y": 0.2, "Width": 0.1, "Height": 0.1 } ] }
          ]
        }
        """;
        File.WriteAllText(_store.FilePathFor(Pdf), json);

        var loaded = _store.Load(Pdf);
        Assert.Equal(2, loaded.Count);
        var first = loaded[0];
        Assert.Equal("ok", first.Id);
        Assert.Equal(HighlightColor.Pink, first.Color);
        var r = first.Rects[0];
        Assert.Equal(0, r.X);
        Assert.Equal(1, r.Width, 9);                 // 오른쪽 끝(1.0)까지만
        Assert.Equal(0.1, r.Height, 9);              // 아래 끝(1.0)까지만
        Assert.All(first.Rects, x => Assert.InRange(x.X + x.Width, 0, 1.0000001));
        // 알 수 없는 색은 노랑, 메모가 null 이면 빈 글, 같은 id 는 새 id 로
        Assert.Equal(HighlightColor.Yellow, loaded[1].Color);
        Assert.Equal("", loaded[1].Memo);
        Assert.NotEqual("ok", loaded[1].Id);
        Assert.Equal(3, loaded[1].Page);
    }

    [Fact]
    public void Long_memo_is_trimmed()
    {
        var a = PdfAnnotation.Create(0, HighlightColor.Yellow, "  " + new string('가', 900) + "  ", [new NormRect(0, 0, 0.5, 0.5)]);
        Assert.Equal(PdfAnnotation.MaxMemoLength, a.Memo.Length);
        _store.Save(Pdf, [a]);
        Assert.Equal(PdfAnnotation.MaxMemoLength, _store.Load(Pdf)[0].Memo.Length);
        Assert.Equal("", PdfAnnotation.ClampMemo(null));
    }

    [Fact]
    public void NormRect_converts_points_and_back_and_hit_tests()
    {
        var pts = new TextRect(72, 144, 216, 18);
        var n = NormRect.FromPoints(pts, 612, 792);
        Assert.InRange(n.X, 0.117, 0.118);
        Assert.InRange(n.Width, 0.352, 0.354);
        var back = n.ToPoints(612, 792);
        Assert.Equal(pts.X, back.X, 9);
        Assert.Equal(pts.Height, back.Height, 9);

        var a = PdfAnnotation.Create(0, HighlightColor.Yellow, null, [n]);
        Assert.True(a.Hit(n.X + n.Width / 2, n.Y + n.Height / 2));
        Assert.False(a.Hit(0.9, 0.9));
    }

    [Fact]
    public void Save_failure_leaves_previous_file_intact()
    {
        _store.Save(Pdf, [Sample(7)]);
        string file = _store.FilePathFor(Pdf);
        // 임시 파일 자리를 폴더로 막아 쓰기를 실패시킨다.
        Directory.CreateDirectory(file + ".tmp");
        Assert.ThrowsAny<Exception>(() => _store.Save(Pdf, [Sample(8)]));
        Directory.Delete(file + ".tmp");
        var loaded = _store.Load(Pdf);
        Assert.Single(loaded);
        Assert.Equal(7, loaded[0].Page);
    }

    [Fact]
    public void Json_shape_is_stable_for_hand_written_files()
    {
        string json = JsonSerializer.Serialize(Sample());
        var back = JsonSerializer.Deserialize<PdfAnnotation>(json);
        Assert.NotNull(back);
        Assert.Equal(2, back!.Rects.Count);
    }
}
