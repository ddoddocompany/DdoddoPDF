using System.Windows;
using System.Windows.Controls;
using DdoddoPDF.Core;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>PDF 쪽 보기: 화면 밖으로 나간 쪽 그림 캐시와 배치 마무리 합치기.</summary>
public sealed class PagesViewTests
{
    private static async Task<PdfDocument> OpenSample(int pages)
    {
        var sizes = Enumerable.Range(0, pages).Select(_ => (400, 500)).ToArray();
        // 화면 스레드를 막고 기다리므로 await 뒤가 그 스레드로 돌아오지 않게 한다(교착 방지).
        return await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create(sizes))).ConfigureAwait(false);
    }

    private static (Window Window, PagesView View) Show(PdfDocument doc)
    {
        var view = new PagesView();
        var window = new Window
        {
            Width = 700, Height = 700, Content = view, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0,      // 화면 밖에 둔다
        };
        window.Resources["Desk"] = System.Windows.Media.Brushes.Gray;
        window.Show();
        view.SetZoom(1.0);
        view.SetDocument(doc);
        return (window, view);
    }

    [Fact]
    public void ScrollingAwayAndBack_ReusesCachedPagesWithoutRerendering()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = OpenSample(40).GetAwaiter().GetResult();
            var (window, view) = Show(doc);
            try
            {
                Assert.True(WpfTestHost.PumpUntil(() => view.RenderRequestCount > 0 && !view.HasPendingRender));
                int firstPageRenders = view.RenderRequestCount;
                Assert.True(view.CachedPageCount >= 1);

                view.GoToPage(30);                                         // 멀리 갔다가
                Assert.True(WpfTestHost.PumpUntil(() => view.CurrentPage == 30 && !view.HasPendingRender));
                int afterFar = view.RenderRequestCount;
                Assert.True(afterFar > firstPageRenders);

                view.GoToPage(0);                                          // 돌아온다
                Assert.True(WpfTestHost.PumpUntil(() => view.CurrentPage == 0));
                WpfTestHost.DoEvents();

                Assert.False(view.HasPendingRender);                       // 기다리지 않고 바로 그림이 있다
                Assert.Equal(afterFar, view.RenderRequestCount);            // 다시 그리지 않았다
                Assert.True(view.CachedBytes <= PagesView.RenderCacheBudgetBytes);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void ZoomChange_DropsStaleCachedImages()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = OpenSample(6).GetAwaiter().GetResult();
            var (window, view) = Show(doc);
            try
            {
                Assert.True(WpfTestHost.PumpUntil(() => view.RenderRequestCount > 0 && !view.HasPendingRender));
                int oldWidth = view.CachedKeys.First().Width;

                view.SetZoom(2.0);
                // 확대가 멈춘 뒤(타이머) 새 배율로 다시 그리고, 그때 옛 배율 그림은 정리된다.
                Assert.True(WpfTestHost.PumpUntil(() => view.CachedPageCount > 0 && view.CachedKeys.All(k => k.Width > oldWidth) && !view.HasPendingRender));

                Assert.All(view.CachedKeys, k => Assert.InRange(k.Width, oldWidth * 2 - 2, oldWidth * 2 + 2));
                Assert.True(view.CachedBytes <= PagesView.RenderCacheBudgetBytes);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void RapidZoomSteps_AreCoalescedAndKeepFirstAnchorPage()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = OpenSample(30).GetAwaiter().GetResult();
            var (window, view) = Show(doc);
            try
            {
                Assert.True(WpfTestHost.PumpUntil(() => !view.HasPendingRender));
                view.GoToPage(10);
                WpfTestHost.PumpUntil(() => view.CurrentPage == 10);

                for (int i = 0; i < 12; i++) view.SetZoom(view.Zoom * 1.1);   // Ctrl+휠을 연달아 돌린 것과 같다
                WpfTestHost.DoEvents();
                WpfTestHost.DoEvents();

                // 확대 전에 보던 쪽 근처에 그대로 머문다.
                Assert.InRange(view.CurrentPage, 9, 11);
                Assert.True(WpfTestHost.PumpUntil(() => !view.HasPendingRender));
            }
            finally { window.Close(); }
        });

    [Fact]
    public void OpeningAnotherDocument_ClearsCache()
        => WpfTestHost.RunSta(() =>
        {
            using var doc = OpenSample(5).GetAwaiter().GetResult();
            var (window, view) = Show(doc);
            try
            {
                Assert.True(WpfTestHost.PumpUntil(() => view.CachedPageCount > 0));

                view.SetDocument(null);

                Assert.Equal(0, view.CachedPageCount);
                Assert.Equal(0, view.CachedBytes);
            }
            finally { window.Close(); }
        });
}
