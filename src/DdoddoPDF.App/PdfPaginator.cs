using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>인쇄할 쪽을 한 장씩 그려 넘긴다.</summary>
public sealed class PdfPaginator : DocumentPaginator
{
    private const double PrintDpi = 300;
    private const int MaxPixelSide = 6000;

    private readonly PdfDocument _doc;
    private readonly int _first;
    private readonly int _count;
    private readonly Rect _area;

    /// <param name="first">처음 쪽(0부터)</param>
    /// <param name="count">인쇄할 쪽 수</param>
    /// <param name="paper">용지 크기(1/96 인치)</param>
    /// <param name="area">그중 프린터가 찍을 수 있는 영역</param>
    public PdfPaginator(PdfDocument doc, int first, int count, Size paper, Rect area)
    {
        _doc = doc;
        _first = first;
        _count = count;
        _area = area;
        PageSize = paper;
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => _count;
    public override Size PageSize { get; set; }
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        int index = _first + pageNumber;
        var (w, h) = _doc.PageSizes[index];
        var p = PrintPlacement.Fit(w, h, _area.X, _area.Y, _area.Width, _area.Height);

        // 그림은 돌리기 전 방향으로 만든다.
        double drawW = p.Rotated ? p.Height : p.Width;
        double drawH = p.Rotated ? p.Width : p.Height;
        double scale = Math.Min(PrintDpi / 96, MaxPixelSide / Math.Max(drawW, drawH));
        int pw = Math.Max(1, (int)(drawW * scale));
        int ph = Math.Max(1, (int)(drawH * scale));
        using var bmp = _doc.RenderForPrintAsync(index, pw, ph).GetAwaiter().GetResult();
        var image = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Bgr32, null, bmp.Pixels, bmp.Stride);
        image.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var center = new Point(p.X + p.Width / 2, p.Y + p.Height / 2);
            if (p.Rotated) dc.PushTransform(new RotateTransform(90, center.X, center.Y));
            dc.DrawImage(image, new Rect(center.X - drawW / 2, center.Y - drawH / 2, drawW, drawH));
            if (p.Rotated) dc.Pop();
        }
        var paper = new Rect(PageSize);
        return new DocumentPage(visual, PageSize, paper, paper);
    }
}
