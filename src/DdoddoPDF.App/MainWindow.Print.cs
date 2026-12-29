using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Xps;

namespace DdoddoPDF.App;

public partial class MainWindow
{
    private XpsDocumentWriter? _printing;

    private void Print_Click(object sender, RoutedEventArgs e) => Print();

    private void PrintCancel_Click(object sender, RoutedEventArgs e) => _printing?.CancelAsync();

    private void Print()
    {
        var doc = _doc;
        if (doc == null && MdActive) { MessageBox.Show(this, "마크다운 문서는 아직 인쇄할 수 없어요.", Title); return; }
        if (doc == null || _printing != null) return;
        try
        {
            var dlg = new PrintDialog
            {
                MinPage = 1,
                MaxPage = (uint)doc.PageCount,
                PageRange = new PageRange(1, doc.PageCount),
                UserPageRangeEnabled = true,
                CurrentPageEnabled = true,
            };
            if (dlg.ShowDialog() != true) return;

            int first = 0, last = doc.PageCount - 1;
            if (dlg.PageRangeSelection == PageRangeSelection.CurrentPage)
                first = last = Pages.CurrentPage;
            else if (dlg.PageRangeSelection == PageRangeSelection.UserPages)
            {
                first = Math.Clamp(Math.Min(dlg.PageRange.PageFrom, dlg.PageRange.PageTo) - 1, 0, last);
                last = Math.Clamp(Math.Max(dlg.PageRange.PageFrom, dlg.PageRange.PageTo) - 1, first, last);
            }

            // 용지 크기와 찍을 수 있는 영역. 프린터가 알려 주지 않으면 창이 준 값을 쓴다.
            var caps = dlg.PrintQueue.GetPrintCapabilities(dlg.PrintTicket);
            var paper = new Size(caps.OrientedPageMediaWidth ?? dlg.PrintableAreaWidth,
                                 caps.OrientedPageMediaHeight ?? dlg.PrintableAreaHeight);
            var a = caps.PageImageableArea;
            var area = a == null ? new Rect(paper) : new Rect(a.OriginWidth, a.OriginHeight, a.ExtentWidth, a.ExtentHeight);

            var paginator = new PdfPaginator(doc, first, last - first + 1, paper, area, Pages.Marks);
            var writer = PrintQueue.CreateXpsDocumentWriter(dlg.PrintQueue);
            int total = paginator.PageCount, done = 0;
            writer.WritingProgressChanged += (_, _) => PrintStatus.Text = $"인쇄 준비 중 {Math.Min(++done, total)} / {total}";
            writer.WritingCompleted += (_, e) =>
            {
                EndPrint();
                if (e.Error != null) ShowPrintError(e.Error);
            };
            _printing = writer;
            PrintButton.IsEnabled = false;
            PrintStatus.Text = $"인쇄 준비 중 0 / {total}";
            PrintProgressPanel.Visibility = Visibility.Visible;
            writer.WriteAsync(paginator, dlg.PrintTicket);
        }
        catch (Exception ex)
        {
            EndPrint();
            ShowPrintError(ex);
        }
    }

    private void EndPrint()
    {
        _printing = null;
        PrintButton.IsEnabled = _doc != null;
        PrintProgressPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowPrintError(Exception ex)
        => MessageBox.Show(this, $"인쇄하지 못했어요.\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
