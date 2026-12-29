using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;

namespace DdoddoPDF.App.Tests;

/// <summary>마크다운 찾기 강조 해제(문서 재구성 없이)와 그림 비동기 읽기.</summary>
public sealed class MarkdownViewerTests
{
    private static readonly Brush Match = Brushes.Yellow, Current = Brushes.Orange;

    private static MarkdownViewer Create(string markdown, string baseDir = "")
    {
        var viewer = new MarkdownViewer();
        viewer.Resources["MatchBg"] = Match;
        viewer.Resources["CurrentMatchBg"] = Current;
        viewer.Resources["Panel"] = Brushes.LightGray;
        viewer.Load(MarkdownParser.Parse(markdown), baseDir);
        return viewer;
    }

    private static T Field<T>(MarkdownViewer v, string name)
        => (T)typeof(MarkdownViewer).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(v)!;

    private static IEnumerable<Run> Runs(MarkdownViewer v)
    {
        var doc = v.Document!;
        for (var p = doc.ContentStart; p != null && p.CompareTo(doc.ContentEnd) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text && p.Parent is Run r) yield return r;
    }

    private static bool HasLocalHighlight(Run r)
    {
        object local = r.ReadLocalValue(TextElement.BackgroundProperty);
        return local is Brush b && (ReferenceEquals(b, Match) || ReferenceEquals(b, Current));
    }

    private const string Sample = "# 제목 foo\n\n본문 foo 와 `foo code` 그리고 **굵은 foo**.\n\n- 목록 foo\n- 둘째\n\n| 가 | 나 |\n|---|---|\n| foo | bar |\n";

    [Fact]
    public void ClearFind_KeepsSameDocument_AndRemovesEveryHighlight()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create(Sample);
            var doc = viewer.Document;

            int found = viewer.Find("foo", matchCase: false);
            viewer.ShowMatch(1);
            Assert.True(found >= 6);
            Assert.Contains(Runs(viewer), HasLocalHighlight);

            viewer.ClearFind();

            Assert.Same(doc, viewer.Document);                       // 문서를 다시 만들지 않았다
            Assert.Equal(0, viewer.MatchCount);
            Assert.DoesNotContain(Runs(viewer), HasLocalHighlight);  // 강조가 모두 사라졌다
        });

    [Fact]
    public void ClearFind_RestoresThemeBoundBackgroundOfInlineCode()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create(Sample);
            // 인라인 코드 Run 은 글꼴을 직접 갖고 있다(코드 블록은 문단이 갖는다).
            List<Run> InlineCode() => Runs(viewer).Where(r => r.ReadLocalValue(TextElement.FontFamilyProperty) != DependencyProperty.UnsetValue).ToList();
            Assert.NotEmpty(InlineCode());
            Assert.All(InlineCode(), r => Assert.IsAssignableFrom<System.Windows.Expression>(r.ReadLocalValue(TextElement.BackgroundProperty)));

            viewer.Find("foo", false);
            viewer.ClearFind();

            var code = InlineCode();
            Assert.Contains(code, r => r.Text.Contains("foo"));
            // 칠하면서 지워졌던 바탕이 값이 아니라 테마 색 연결로 돌아왔다.
            Assert.All(code, r => Assert.IsAssignableFrom<System.Windows.Expression>(r.ReadLocalValue(TextElement.BackgroundProperty)));
        });

    [Fact]
    public void Find_ManyMatchesInsideOneInlineCode_SurvivesRepeatedFindAndClear()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create("앞 `aaa aaa aaa` 뒤 aaa");
            for (int round = 0; round < 3; round++)
            {
                Assert.Equal(4, viewer.Find("aaa", true));
                viewer.ShowMatch(2);
                viewer.ClearFind();
                Assert.DoesNotContain(Runs(viewer), HasLocalHighlight);
                var code = Runs(viewer).Where(r => r.ReadLocalValue(TextElement.FontFamilyProperty) != DependencyProperty.UnsetValue);
                Assert.All(code, r => Assert.IsAssignableFrom<System.Windows.Expression>(r.ReadLocalValue(TextElement.BackgroundProperty)));
            }
        });

    [Fact]
    public void Find_AfterClear_UsesCachedTextAndStillMatchesExactly()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create(Sample);

            int first = viewer.Find("foo", false);
            string? flat = Field<string?>(viewer, "_flat");
            viewer.ClearFind();
            int again = viewer.Find("foo", false);

            Assert.Equal(first, again);
            Assert.Same(flat, Field<string?>(viewer, "_flat"));      // 글자 모음을 다시 만들지 않았다
            foreach (var range in Field<List<TextRange?>>(viewer, "_ranges"))
                Assert.Equal("foo", range!.Text, ignoreCase: true);   // 칠하고 걷은 뒤에도 위치가 정확하다
        });

    [Fact]
    public void Find_RepeatedWithDifferentQueries_KeepsRangesAccurate()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create(Sample);
            foreach (string q in new[] { "foo", "code", "굵은", "o", "본문", "foo" })
            {
                int n = viewer.Find(q, false);
                Assert.True(n > 0, q);
                var ranges = Field<List<TextRange?>>(viewer, "_ranges");
                Assert.Equal(n, ranges.Count);
                foreach (var r in ranges) Assert.Equal(q, r!.Text, ignoreCase: true);
                viewer.ShowMatch(n - 1);
                if (q != "o") viewer.ClearFind();                     // 일부는 걷지 않고 바로 다시 찾는다
            }
        });

    [Fact]
    public void ClearFind_ManyMatches_DetachPathKeepsDocumentAndClearsAll()
        => WpfTestHost.RunSta(() =>
        {
            string text = string.Join("\n\n", Enumerable.Range(0, 300).Select(i => $"줄 {i} abc 와 `abc{i}`"));
            var viewer = Create(text);
            var doc = viewer.Document;

            int n = viewer.Find("abc", true);
            Assert.True(n >= 600);
            viewer.ClearFind();

            Assert.Same(doc, viewer.Document);
            Assert.DoesNotContain(Runs(viewer), HasLocalHighlight);
            Assert.Equal(n, viewer.Find("abc", true));                // 다시 찾아도 같은 개수
        });

    [Fact]
    public void ClearFind_WithoutPriorFind_IsNoOp()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create(Sample);
            var doc = viewer.Document;
            viewer.ClearFind();
            Assert.Same(doc, viewer.Document);
        });

    [Fact]
    public void Load_ResetsCachedText()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create("alpha beta");
            Assert.Equal(1, viewer.Find("alpha", false));
            viewer.Load(MarkdownParser.Parse("gamma delta"), "");

            Assert.Equal(0, viewer.Find("alpha", false));
            Assert.Equal(1, viewer.Find("gamma", false));
        });

    // ---------- 그림 비동기 읽기 ----------

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-md-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WritePng(string path, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        Array.Fill(pixels, (byte)200);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static IEnumerable<Image> Images(MarkdownViewer v)
    {
        var doc = v.Document!;
        for (var p = doc.ContentStart; p != null && p.CompareTo(doc.ContentEnd) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement
                && p.GetAdjacentElement(LogicalDirection.Forward) is Image img) yield return img;
    }

    [Fact]
    public void Images_LoadInBackground_AndBigOnesAreDownscaled()
        => WpfTestHost.RunSta(() =>
        {
            string dir = TempDir();
            WritePng(Path.Combine(dir, "small.png"), 120, 60);
            WritePng(Path.Combine(dir, "big.png"), 5000, 100);
            var viewer = Create("![작은](small.png)\n\n![큰](big.png)\n", dir);

            var images = Images(viewer).ToList();
            Assert.Equal(2, images.Count);
            Assert.All(images, i => Assert.Null(i.Source));                // 문서를 만드는 동안에는 읽지 않는다

            Assert.True(WpfTestHost.PumpUntil(() => images.All(i => i.Source != null)));
            Assert.Equal(120, ((BitmapSource)images[0].Source).PixelWidth);
            int limit = viewer.DecodeWidthLimit();
            int bigWidth = ((BitmapSource)images[1].Source).PixelWidth;
            Assert.InRange(limit, 900, 2400);
            Assert.True(bigWidth <= limit && bigWidth < 5000, $"{bigWidth} > {limit}");
        });

    [Fact]
    public void Images_Missing_ShowAltTextImmediately()
        => WpfTestHost.RunSta(() =>
        {
            var viewer = Create("![없는 그림](nope.png)", TempDir());

            Assert.Empty(Images(viewer));
            Assert.Equal(1, viewer.Find("[없는 그림]", false));         // 대체 글은 그대로 찾을 수 있다
        });

    [Fact]
    public void Images_Corrupt_FallBackToAltTextInPlace()
        => WpfTestHost.RunSta(() =>
        {
            string dir = TempDir();
            File.WriteAllText(Path.Combine(dir, "bad.png"), "이건 그림이 아니다");
            var viewer = Create("앞 ![깨진](bad.png) 뒤", dir);
            var container = Assert.Single(Images(viewer).Select(i => (InlineUIContainer)i.Parent!).Select(c => c));

            Assert.True(WpfTestHost.PumpUntil(() => container.Child is TextBlock));
            Assert.Equal("[깨진]", ((TextBlock)container.Child).Text);
        });

    [Fact]
    public void Images_LateResultIsDroppedWhenDocumentWasRebuilt()
        => WpfTestHost.RunSta(() =>
        {
            string dir = TempDir();
            WritePng(Path.Combine(dir, "a.png"), 50, 50);
            var viewer = Create("![a](a.png)", dir);
            var old = Images(viewer).Single();

            viewer.Load(MarkdownParser.Parse("글만 있는 문서"), dir);     // 읽기가 끝나기 전에 문서를 바꾼다

            Assert.False(WpfTestHost.PumpUntil(() => old.Source != null, 800));
            Assert.Empty(Images(viewer));
        });
}
