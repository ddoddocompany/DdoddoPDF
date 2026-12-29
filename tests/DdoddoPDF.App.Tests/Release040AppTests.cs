using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>픽셀 버퍼 풀은 프로세스에 하나라, 모아 둔 양을 검사하는 시험은 다른 시험과 함께 돌리지 않는다.</summary>
[CollectionDefinition("PixelBufferPool", DisableParallelization = true)]
public sealed class PixelBufferPoolCollection;

/// <summary>v0.4.0 화면: 손글씨·지우개·실행 취소, 문구 고치기·덧쓰기, 메모리 정리, 인쇄 받기 폴더.</summary>
[Collection("PixelBufferPool")]
public sealed class Release040AppTests
{
    private static PdfDocument Open(byte[] data)
        => PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(data)).ConfigureAwait(false).GetAwaiter().GetResult();

    private static (int W, int H)[] Same(int count) => Enumerable.Repeat((400, 500), count).ToArray();

    private static void WithView(PdfDocument doc, Action<PagesView> body)
    {
        var view = new PagesView();
        var window = new Window
        {
            Width = 900, Height = 700, Content = view, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0,
        };
        window.Resources["Desk"] = Brushes.Gray;
        window.Show();
        try
        {
            view.SetZoom(0.75);                       // 1pt = 1 DIP
            view.SetDocument(doc);
            WpfTestHost.DoEvents();
            body(view);
        }
        finally
        {
            view.SetDocument(null);
            window.Close();
        }
    }

    private static Rect Frame(PagesView view, int index = 0)
        => ((Canvas)view.Content).Children.OfType<Border>()
            .Select(b => new Rect(Canvas.GetLeft(b), Canvas.GetTop(b), b.Width, b.Height))
            .OrderBy(r => r.Top).ElementAt(index);

    private static void Draw(PagesView view, InkKind kind, params Point[] onPage)
    {
        var page = Frame(view);
        Assert.True(view.BeginStroke(new Point(page.X + onPage[0].X, page.Y + onPage[0].Y), kind));
        foreach (var p in onPage.Skip(1)) view.ContinueStroke(new Point(page.X + p.X, page.Y + p.Y));
        view.EndStroke();
    }

    private static (int R, int G, int B) PixelAt(BitmapSource image, double nx, double ny)
    {
        var data = new byte[4];
        image.CopyPixels(new Int32Rect((int)(nx * image.PixelWidth), (int)(ny * image.PixelHeight), 1, 1), data, 4, 0);
        return (data[2], data[1], data[0]);
    }

    private static T Wait<T>(Task<T> task)
    {
        Assert.True(WpfTestHost.PumpUntil(() => task.IsCompleted));
        return task.GetAwaiter().GetResult();
    }

    // ---------- 손글씨 ----------

    [Fact]
    public void Stroke_IsStoredAsPageRatiosAndCanBeUndoneAndRedone()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create(Same(2)));
            WithView(doc, view =>
            {
                int changes = 0;
                view.MarksChanged += (_, _) => changes++;
                view.PenColor = MarkStyle.Red;
                view.PenWidth = 4;

                Draw(view, InkKind.Pen, new Point(40, 100), new Point(200, 100), new Point(360, 250));

                var s = Assert.Single(view.Marks.Ink);
                Assert.Equal((0, MarkStyle.Red, 3d, 1d), (s.Page, s.Color, s.Width, s.Opacity));
                Assert.Equal(3, s.Points.Count);
                Assert.Equal(0.1, s.Points[0].X, 2);
                Assert.Equal(0.2, s.Points[0].Y, 2);
                Assert.True(view.CanUndo);

                view.Undo();
                Assert.Empty(view.Marks.Ink);
                Assert.True(view.CanRedo);
                view.Redo();
                Assert.Equal(s.Id, Assert.Single(view.Marks.Ink).Id);
                Assert.Equal(3, changes);
            });
        });

    [Fact]
    public void Stroke_OnARotatedViewKeepsUnrotatedPageCoordinates()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create((400, 500)));
            WithView(doc, view =>
            {
                view.SetRotation(1);                  // 화면에는 500×400
                WpfTestHost.DoEvents();

                Draw(view, InkKind.Pen, new Point(100, 40));

                var p = Assert.Single(view.Marks.Ink).Points[0];
                Assert.Equal(0.1, p.X, 2);            // 화면 위에서 40 → 원래 쪽의 x 40/400
                Assert.Equal(0.8, p.Y, 2);            // 화면 왼쪽에서 100 → 원래 쪽의 y (500-100)/500
            });
        });

    [Fact]
    public void Eraser_RemovesTouchedStrokesAsOneUndoStep()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create((400, 500)));
            WithView(doc, view =>
            {
                Draw(view, InkKind.Pen, new Point(50, 100), new Point(350, 100));
                Draw(view, InkKind.Highlighter, new Point(50, 200), new Point(350, 200));
                Draw(view, InkKind.Pen, new Point(50, 400), new Point(350, 400));
                var page = Frame(view);

                view.BeginErase();
                view.EraseAt(new Point(page.X + 100, page.Y + 103));
                view.EraseAt(new Point(page.X + 100, page.Y + 200));
                view.EraseAt(new Point(page.X + 100, page.Y + 300));       // 빈 곳
                view.EndErase();

                Assert.Single(view.Marks.Ink);
                view.Undo();
                Assert.Equal(3, view.Marks.Ink.Count);
            });
        });

    [Fact]
    public void ToolChange_CancelsSelectionToolsAndDocumentChangeDropsAnUnfinishedStroke()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create((400, 500)));
            WithView(doc, view =>
            {
                view.BeginRegionCapture();
                view.Tool = EditTool.Pen;
                Assert.False(view.IsRegionCapturing);

                var page = Frame(view);
                view.BeginStroke(new Point(page.X + 10, page.Y + 10), InkKind.Pen);
                view.SetDocument(doc);
                view.EndStroke();
                Assert.Empty(view.Marks.Ink);
            });
        });

    // ---------- 문구 ----------

    [Fact]
    public void ReplaceSuggestion_ReadsOldTextSizeAndBackground()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.CreateText("가나다라"));       // 글자 20pt, 시작 x=40, 밑선은 위에서 100
            WithView(doc, view =>
            {
                var found = Wait(view.SuggestReplaceAsync(doc, 0, new NormRect(0.09, 0.19, 0.22, 0.08)));

                Assert.Equal("가나다라", found.Text);
                Assert.Equal(MarkStyle.White, found.Background);
                Assert.InRange(found.FontSize, 14, 24);
                Assert.True(found.Box.X <= 0.1 && found.Box.X + found.Box.Width >= 0.3 - 1e-6, $"{found.Box}");
            });
        });

    [Fact]
    public void TextEdits_AppearInTheCopiedPictureAndCanBeEditedAndUndone()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create((400, 500)));
            WithView(doc, view =>
            {
                view.ReplaceText(0, new NormRect(0.5, 0.5, 0.4, 0.2), "", 12, MarkStyle.Black, MarkStyle.Blue);
                view.AddText(0, new Point(0.99, 0.99), "오른쪽 아래", 20, MarkStyle.Red);

                var added = view.Marks.Texts[1];
                Assert.True(added.Box.X + added.Box.Width <= 1 + 1e-9, "쪽 밖으로 나가지 않는다");
                Assert.True(added.Box.Y + added.Box.Height <= 1 + 1e-9);
                Assert.Equal((30, 102, 208), PixelAt(Wait(view.RenderPageImageAsync(0))!, 0.7, 0.6));

                view.UpdateTextEdit(view.Marks.Texts[0], "", 12, MarkStyle.Black, MarkStyle.Green);
                Assert.Equal((46, 158, 68), PixelAt(Wait(view.RenderPageImageAsync(0))!, 0.7, 0.6));
                view.Undo();
                Assert.Equal(MarkStyle.Blue, view.Marks.Texts[0].Background);

                view.UpdateTextEdit(view.Marks.Texts[1], "  ", 20, MarkStyle.Red, null);   // 빈 글이면 지운다
                Assert.Single(view.Marks.Texts);
            });
        });

    [Fact]
    public void PrintedPage_IncludesEdits()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create((400, 500)));
            var marks = new PageMarks([], [],
                [TextOverlayEdit.Create(0, TextEditKind.Replace, new NormRect(0.25, 0.25, 0.5, 0.5), "", 12, MarkStyle.Black, MarkStyle.Blue)]);
            var paper = new Size(400, 500);
            var page = new PdfPaginator(doc, 0, 1, paper, new Rect(paper), marks).GetPage(0);
            var target = new RenderTargetBitmap(400, 500, 96, 96, PixelFormats.Pbgra32);

            target.Render(page.Visual);

            Assert.Equal((30, 102, 208), PixelAt(target, 0.5, 0.5));
        });

    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 13.5 ", 13.5)]
    [InlineData("1", 4)]
    [InlineData("999", 144)]
    [InlineData("abc", 11)]
    [InlineData("", 11)]
    public void TextDialog_SizeIsClampedOrKept(string input, double expected)
        => Assert.Equal(expected, TextEditDialog.ParseSize(input, 11));

    // ---------- 메모리 ----------

    [Fact]
    public void TrimMemory_EmptiesCacheAndPoolAndRedrawsAfterwards()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create(Same(6)));
            WithView(doc, view =>
            {
                Assert.True(WpfTestHost.PumpUntil(() => !view.HasPendingRender));
                Assert.True(view.CachedBytes > 0);
                var images = () => ((Canvas)view.Content).Children.OfType<Border>()
                    .Select(b => ((Grid)b.Child).Children.OfType<Image>().Single()).ToList();
                int drawn = images().Count(i => i.Source != null);

                view.TrimMemory(releaseOffscreen: false);             // 가만히 둔 창
                Assert.Equal(0, view.CachedBytes);
                Assert.Equal(0, view.CachedPageCount);
                Assert.Equal(0, PixelBufferPool.RetainedBytes);
                Assert.Equal(drawn, images().Count(i => i.Source != null));

                view.TrimMemory(releaseOffscreen: true);              // 내린 창: 보이는 쪽만 남긴다
                Assert.NotNull(images()[0].Source);
                Assert.True(images().Count(i => i.Source != null) < drawn);

                view.RefreshVisible();
                Assert.True(WpfTestHost.PumpUntil(() => !view.HasPendingRender));
            });
        });

    [Fact]
    public void Thumbnails_TrimDropsOnlyPagesThatAreNotOnScreen()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(SamplePdf.Create(Same(60)));
            var list = new ThumbnailList();
            var window = new Window
            {
                Width = 220, Height = 500, Content = list, ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0,
            };
            window.Resources["Panel"] = Brushes.White;
            window.Resources["Ink"] = Brushes.Black;
            window.Show();
            try
            {
                list.SetDocument(doc);
                Assert.True(WpfTestHost.PumpUntil(() => list.CachedCount > 0));
                for (int i = 10; i < 60; i += 10) { list.ScrollIntoView(list.Items[i]); WpfTestHost.DoEvents(); }
                Assert.True(WpfTestHost.PumpUntil(() => list.CachedCount > 8));
                int before = list.CachedCount;

                list.TrimMemory();

                Assert.True(list.CachedCount < before, $"{before} -> {list.CachedCount}");
            }
            finally { list.SetDocument(null); window.Close(); }
        });

    // ---------- 인쇄 받기 ----------

    [Theory]
    [InlineData(@"C:\p\문서.pdf", true)]
    [InlineData(@"C:\p\A.PDF", true)]
    [InlineData(@"C:\p\~$문서.pdf", false)]
    [InlineData(@"C:\p\.hidden.pdf", false)]
    [InlineData(@"C:\p\문서.pdf.tmp", false)]
    [InlineData(@"C:\p\문서.txt", false)]
    [InlineData(@"C:\p\.pdf", false)]
    public void PrintWatch_AcceptsOnlyPdfNames(string path, bool expected)
        => Assert.Equal(expected, PrintDropWatcher.IsCandidate(path));

    [Fact]
    public void PrintWatch_FolderFallsBackToTheDefault()
    {
        Assert.Equal(PrintDropWatcher.DefaultFolder, PrintDropWatcher.ResolveFolder(""));
        Assert.Equal(PrintDropWatcher.DefaultFolder, PrintDropWatcher.ResolveFolder("상대\\경로"));
        Assert.Equal(@"D:\인쇄", PrintDropWatcher.ResolveFolder(@"  D:\인쇄 "));
        Assert.EndsWith("DdoddoPDF_Print", PrintDropWatcher.DefaultFolder);
    }

    [Fact]
    public async Task PrintWatch_ReportsAFinishedPdfOnceAndIgnoresTheRest()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ddoddopdf-print-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        byte[] pdf = SamplePdf.Create((300, 400));
        File.WriteAllBytes(Path.Combine(folder, "전부터 있던.pdf"), pdf);
        var found = new ConcurrentQueue<string>();
        try
        {
            using var watcher = new PrintDropWatcher(folder, TimeSpan.FromMilliseconds(50));
            watcher.Ready += found.Enqueue;
            watcher.Start();

            File.WriteAllText(Path.Combine(folder, "메모.txt"), "x");
            File.WriteAllBytes(Path.Combine(folder, "~임시.pdf"), pdf);
            string target = Path.Combine(folder, "인쇄.pdf");
            using (var writing = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                writing.Write(pdf.AsSpan(0, pdf.Length / 2));     // 인쇄 프로그램이 쓰는 중
                writing.Flush();
                await Task.Delay(400);
                Assert.Empty(found);
                writing.Write(pdf.AsSpan(pdf.Length / 2));
            }

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (found.IsEmpty && DateTime.UtcNow < deadline) await Task.Delay(50);
            await Task.Delay(400);
            Assert.Equal([target], found);
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---------- Word ----------

    private sealed class FakeEngine(string name, bool available, Action<string>? make) : IWordConvertEngine
    {
        public int Calls;
        public string Name => name;
        public bool IsAvailable => available;
        public Task ConvertAsync(string inputPath, string outputPdfPath, CancellationToken cancel)
        {
            Calls++;
            if (make == null) throw new InvalidOperationException("실패");
            make(outputPdfPath);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Word_FallsBackToTheNextEngineAndReusesTheResult()
    {
        string source = SamplePdf.WriteTemp([1, 2, 3], "보고서.docx");
        string cache = Path.Combine(Path.GetDirectoryName(source)!, "converted");
        var broken = new FakeEngine("첫째", true, null);
        var missing = new FakeEngine("없음", false, null);
        var working = new FakeEngine("둘째", true, path => File.WriteAllBytes(path, [9]));
        var converter = new WordToPdfConverter([broken, missing, working], cache);

        string first = await converter.ConvertAsync(source);
        string again = await converter.ConvertAsync(source);

        Assert.Equal(first, again);
        Assert.Equal("보고서.pdf", Path.GetFileName(first));
        Assert.Equal((1, 0, 1), (broken.Calls, missing.Calls, working.Calls));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(first)!));
    }

    [Fact]
    public async Task Word_ExplainsWhenNothingCanConvert()
    {
        string source = SamplePdf.WriteTemp([1], "글.rtf");
        string cache = Path.Combine(Path.GetDirectoryName(source)!, "converted");

        var none = await Assert.ThrowsAsync<WordConvertException>(() => new WordToPdfConverter([], cache).ConvertAsync(source));
        Assert.Contains("LibreOffice", none.Message);
        var failed = await Assert.ThrowsAsync<WordConvertException>(() =>
            new WordToPdfConverter([new FakeEngine("첫째", true, null)], cache).ConvertAsync(source));
        Assert.Contains("첫째: 실패", failed.Message);
        Assert.False(WordToPdfConverter.IsWordPath("a.pdf"));
        Assert.True(WordToPdfConverter.IsWordPath("A.DOCX"));
    }

    /// <summary>실제 Microsoft Word 를 띄운다. 평소에는 돌지 않고 DDODDOPDF_WORD_TEST=1 일 때만 확인한다.</summary>
    [Fact]
    public async Task Word_RealMicrosoftWordConvertsWhenAskedFor()
    {
        if (Environment.GetEnvironmentVariable("DDODDOPDF_WORD_TEST") != "1") return;
        var engine = new MsWordEngine();
        Assert.True(engine.IsAvailable, "Word 가 설치되어 있지 않다");
        string source = SamplePdf.WriteTemp(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi DdoddoPDF word test\par}"), "시험 문서.rtf");
        string cache = Path.Combine(Path.GetDirectoryName(source)!, "converted");

        int before = System.Diagnostics.Process.GetProcessesByName("WINWORD").Length;

        string pdf = await new WordToPdfConverter([engine], cache).ConvertAsync(source);

        // 띄운 Word 는 남지 않아야 한다(끝나는 데 조금 걸릴 수 있다).
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (System.Diagnostics.Process.GetProcessesByName("WINWORD").Length > before && DateTime.UtcNow < deadline)
            await Task.Delay(200);
        Assert.Equal(before, System.Diagnostics.Process.GetProcessesByName("WINWORD").Length);

        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, pdf);
        Assert.Equal(1, doc.PageCount);
        Assert.Contains("DdoddoPDF word test", await doc.GetTextAsync(0, 0, int.MaxValue));
    }
}
