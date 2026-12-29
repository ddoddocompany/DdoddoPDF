using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>v0.3.0 화면: 두 쪽 배치·쪽 넘김·맞춤, 영역 캡처와 쪽 그림, 문서 정보 항목.</summary>
public sealed class Release030AppTests
{
    private static PdfDocument Open(params (int W, int H)[] sizes)
        => PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create(sizes))).ConfigureAwait(false).GetAwaiter().GetResult();

    private static (int W, int H)[] Same(int count) => Enumerable.Repeat((400, 500), count).ToArray();

    private static void WithView(PdfDocument doc, Action<PagesView> body, bool twoPage = true, bool cover = true)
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
            view.SetSpread(twoPage, cover);
            view.SetZoom(0.5);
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

    /// <summary>화면에 만든 쪽 틀의 (왼쪽, 위, 너비, 높이). 쪽 번호 순서.</summary>
    private static List<Rect> Frames(PagesView view)
        => ((Canvas)view.Content).Children.OfType<Border>()
            .Select(b => new Rect(Canvas.GetLeft(b), Canvas.GetTop(b), b.Width, b.Height))
            .OrderBy(r => r.Top).ThenBy(r => r.Left).ToList();

    [Fact]
    public void TwoPage_CoverAloneThenPairsSideBySide()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(5));
            WithView(doc, view =>
            {
                var f = Frames(view);
                double middle = view.ViewportWidth / 2;

                Assert.True(f.Count >= 3);
                Assert.InRange(f[0].Left + f[0].Width / 2, middle - 1, middle + 1);       // 표지는 가운데
                Assert.Equal(f[1].Top, f[2].Top, 3);                                       // 2-3쪽은 같은 줄
                Assert.True(f[1].Right < f[2].Left);
                Assert.True(f[1].Top > f[0].Bottom);
                Assert.InRange((f[1].Left + f[2].Right) / 2, middle - 1, middle + 1);      // 펼침 가운데 = 화면 가운데
            });
        });

    [Fact]
    public void TwoPage_WithoutCoverPairsFromTheFirstPage()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(5));
            WithView(doc, view =>
            {
                var f = Frames(view);
                Assert.Equal(f[0].Top, f[1].Top, 3);
                Assert.Equal((0, 2), view.CurrentRow);
            }, cover: false);
        });

    [Fact]
    public void TwoPage_StepsByRowAndReportsTheRow()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(8));
            WithView(doc, view =>
            {
                Assert.Equal(0, view.CurrentPage);
                Assert.False(view.CanStep(-1));

                view.StepPage(+1);
                Assert.Equal(1, view.CurrentPage);
                Assert.Equal((1, 2), view.CurrentRow);

                view.StepPage(+1);
                Assert.Equal(3, view.CurrentPage);

                view.GoToPage(4);                            // 오른쪽 쪽을 직접 골라도
                Assert.Equal(4, view.CurrentPage);
                Assert.Equal((3, 2), view.CurrentRow);
                view.StepPage(-1);                           // 앞 펼침으로
                Assert.Equal(1, view.CurrentPage);

                view.GoToPage(7);
                Assert.Equal((7, 1), view.CurrentRow);
                Assert.False(view.CanStep(+1));
            });
        });

    [Fact]
    public void TwoPage_TogglingKeepsTheCurrentPageAndSingleModeStepsByPage()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(12));
            WithView(doc, view =>
            {
                view.GoToPage(6);
                view.SetSpread(true, true);
                Assert.Equal(6, view.CurrentPage);
                Assert.Equal((5, 2), view.CurrentRow);

                view.SetSpread(false, true);
                Assert.Equal(6, view.CurrentPage);
                Assert.Equal((6, 1), view.CurrentRow);
                view.StepPage(+1);
                Assert.Equal(7, view.CurrentPage);
            }, twoPage: false);
        });

    [Fact]
    public void TwoPage_FitWidthFitsBothPagesAndCoverUsesTheSameZoom()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(5));
            WithView(doc, view =>
            {
                view.SetMode(ZoomMode.FitWidth);
                WpfTestHost.DoEvents();
                double onCover = view.Zoom;

                view.GoToPage(1);
                view.SetMode(ZoomMode.FitWidth);
                WpfTestHost.DoEvents();
                var pair = Frames(view).Where(r => r.Top > view.VerticalOffset - 20).Take(2).ToList();

                Assert.InRange(view.Zoom, onCover - 0.02, onCover + 0.02);
                Assert.True(pair[1].Right - pair[0].Left <= view.ViewportWidth);
                Assert.True(pair[1].Right - pair[0].Left >= view.ViewportWidth - 50);
                Assert.Equal(0, view.ScrollableWidth);
            });
        });

    [Fact]
    public void TwoPage_TextSelectionHitTestPicksTheRightHandPage()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(5));
            WithView(doc, view =>
            {
                // 오른쪽 쪽(3쪽) 안의 네모는 3쪽만 담는다: 결과 그림 너비가 그 네모와 비례한다.
                var right = Frames(view)[2];
                var image = view.RenderRegionAsync(new Rect(right.Left + 10, right.Top + 10, 100, 50));
                Assert.True(WpfTestHost.PumpUntil(() => image.IsCompleted));
                Assert.Equal(2.0, (double)image.Result!.PixelWidth / image.Result.PixelHeight, 1);
            });
        });

    private static byte[] Pixels(BitmapSource source)
    {
        var data = new byte[source.PixelWidth * 4 * source.PixelHeight];
        source.CopyPixels(data, source.PixelWidth * 4, 0);
        return data;
    }

    private static BitmapSource Wait(Task<BitmapSource?> task)
    {
        Assert.True(WpfTestHost.PumpUntil(() => task.IsCompleted));
        return Assert.IsAssignableFrom<BitmapSource>(task.GetAwaiter().GetResult());
    }

    [Fact]
    public void RegionImage_IsAtLeast200DpiAndSpansBothPagesOfASpread()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(5));
            WithView(doc, view =>
            {
                var f = Frames(view);
                var across = new Rect(f[1].Left + 5, f[1].Top + 5, f[2].Right - f[1].Left - 10, 40);

                var image = Wait(view.RenderRegionAsync(across));

                double perDip = image.PixelWidth / across.Width;
                Assert.True(perDip >= 200 / (96 * view.Zoom) - 0.05, $"{perDip}");
                Assert.Equal(image.PixelHeight, (int)Math.Floor(40 * perDip + 1e-6), 1.0);
                Assert.True((long)image.PixelWidth * image.PixelHeight <= ImageExport.MaxPixels);
            });
        });

    [Fact]
    public void RegionImage_TrimsDeskMarginAndReturnsNullOffPage()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(3));
            WithView(doc, view =>
            {
                var page = Frames(view)[0];

                var image = Wait(view.RenderRegionAsync(new Rect(page.Left - 100, page.Top - 10, 150, 60)));   // 왼쪽 위 바깥 포함
                Assert.Equal(1.0, (double)image.PixelWidth / image.PixelHeight, 1);                            // 쪽 안 50×50 만

                var none = view.RenderRegionAsync(new Rect(0, 0, 5, 5));
                Assert.True(WpfTestHost.PumpUntil(() => none.IsCompleted));
                Assert.Null(none.Result);
            }, twoPage: false);
        });

    [Fact]
    public void RegionImage_IncludesHighlights()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(2));
            WithView(doc, view =>
            {
                view.SetAnnotations([PdfAnnotation.Create(0, HighlightColor.Yellow, null, [new NormRect(0.5, 0.5, 0.4, 0.2)])]);
                var page = Frames(view)[0];

                var image = Wait(view.RenderRegionAsync(page));

                var data = Pixels(image);
                int At(double nx, double ny) => (int)(ny * image.PixelHeight) * image.PixelWidth * 4 + (int)(nx * image.PixelWidth) * 4;
                int marked = At(0.7, 0.6), plain = At(0.2, 0.6);
                Assert.True(data[marked] < 200, $"파랑 {data[marked]}");          // 노랑은 파랑 성분이 낮다
                Assert.Equal(255, data[plain]);
            }, twoPage: false);
        });

    [Fact]
    public void PageImage_Is200DpiAndFollowsRotation()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open((360, 720));
            WithView(doc, view =>
            {
                var upright = Wait(view.RenderPageImageAsync(0));
                Assert.Equal((1000, 2000), (upright.PixelWidth, upright.PixelHeight));
                Assert.Equal(200, upright.DpiX, 0.5);

                view.SetRotation(1);
                var turned = Wait(view.RenderPageImageAsync(0));
                Assert.Equal((2000, 1000), (turned.PixelWidth, turned.PixelHeight));
            }, twoPage: false);
        });

    [Fact]
    public void WritePng_ReplacesExistingFileAndLeavesNoTemp()
        => WpfTestHost.RunSta(() =>
        {
            string path = SamplePdf.WriteTemp([1, 2, 3], "그림.png");
            var image = BitmapSource.Create(2, 2, 200, 200, PixelFormats.Bgr32, null, new byte[16], 8);
            image.Freeze();

            MainWindow.WritePng(image, path);

            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, File.ReadAllBytes(path)[..4]);
            Assert.False(File.Exists(path + ".tmp"));
        });

    [Fact]
    public void RegionCapture_ModeStartsCancelsAndEndsWhenDocumentChanges()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = Open(Same(3));
            WithView(doc, view =>
            {
                int changes = 0;
                view.RegionCaptureChanged += (_, _) => changes++;

                view.BeginRegionCapture();
                Assert.True(view.IsRegionCapturing);
                view.CancelRegionCapture();
                Assert.False(view.IsRegionCapturing);

                view.BeginRegionCapture();
                view.SetRotation(1);
                Assert.False(view.IsRegionCapturing);

                view.BeginRegionCapture();
                view.SetDocument(null);
                Assert.False(view.IsRegionCapturing);
                Assert.Equal(6, changes);

                view.BeginRegionCapture();                  // 문서가 없으면 시작하지 않는다
                Assert.False(view.IsRegionCapturing);
            });
        });

    [Fact]
    public void DocumentInfo_ListsFilePageAndProperties()
    {
        var sections = DocumentInfoWindow.Describe(@"C:\문서\책.pdf", 1_468_006, 12, 2, (595.3, 841.9), "A4 · 210 × 297 mm",
            new PdfMetadata("제목", "", "", "", "워드", "", "1.7"));
        var rows = sections.SelectMany(s => s.Rows).ToDictionary(r => r.Label, r => r.Value);

        Assert.Equal("책.pdf", rows["파일 이름"]);
        Assert.Equal(@"C:\문서", rows["위치"]);
        Assert.Equal("1.4 MB (1,468,006 바이트)", rows["파일 크기"]);
        Assert.Equal("1.7", rows["PDF 버전"]);
        Assert.Equal("12쪽", rows["쪽 수"]);
        Assert.Equal("A4 · 210 × 297 mm  (595.3 × 841.9 pt)", rows["3쪽 크기"]);
        Assert.Equal("제목", rows["제목"]);
        Assert.Equal("(없음)", rows["작성자"]);
        Assert.Equal("워드", rows["만든 프로그램"]);
        Assert.Equal("(없음)", rows["PDF 변환 도구"]);
    }

    [Theory]
    [InlineData(0, "0 바이트")]
    [InlineData(1023, "1,023 바이트")]
    [InlineData(1024, "1 KB (1,024 바이트)")]
    public void FileSizeText_UsesBinaryUnits(long bytes, string expected)
        => Assert.Equal(expected, DocumentInfoWindow.FileSizeText(bytes));
}
