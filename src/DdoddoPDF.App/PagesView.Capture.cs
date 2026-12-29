using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>
/// 영역 캡처(네모를 끌어 고르기)와 쪽 그림 만들기. 화면 그림을 늘려 쓰지 않고 PDFium 으로 다시 그려 선명하게 만든다.
/// 화면에 보이는 형광펜은 함께 담고, 찾기·글자 선택 표시는 담지 않는다.
/// </summary>
public sealed partial class PagesView
{
    private const double MinRegionSide = 4;        // 이보다 작은 네모는 잘못 누른 것으로 본다

    private Rectangle? _regionBox;
    private Point _regionStart;

    /// <summary>영역 캡처 중이다(네모를 끌기 전 포함).</summary>
    public bool IsRegionCapturing { get; private set; }

    /// <summary>영역 캡처를 시작하거나 끝냈다.</summary>
    public event EventHandler? RegionCaptureChanged;

    /// <summary>네모를 다 끌었다. 좌표는 <see cref="RenderRegionAsync"/> 에 그대로 넘긴다.</summary>
    public event Action<Rect>? RegionSelected;

    private void InitRegionCapture() => _canvas.LostMouseCapture += (_, _) => HideRegionBox();

    public void BeginRegionCapture()
    {
        if (_doc == null || IsRegionCapturing) return;
        EndDrag();
        ClearSelection();
        HideMemoTip();
        IsRegionCapturing = true;
        _canvas.Cursor = Cursors.Cross;
        RegionCaptureChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CancelRegionCapture()
    {
        if (!IsRegionCapturing) return;
        IsRegionCapturing = false;
        if (_drag == Drag.Region) EndDrag();
        HideRegionBox();
        _canvas.Cursor = null;
        RegionCaptureChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StartRegionDrag(MouseButtonEventArgs e)
    {
        _regionStart = e.GetPosition(_canvas);
        StartDrag(Drag.Region, e);
    }

    /// <summary>시작점에서 지금 위치까지 점선 네모를 그린다.</summary>
    internal void UpdateRegionBox(Point current) => ShowRegionBox(new Rect(_regionStart, current));

    internal void ShowRegionBox(Rect r)
    {
        if (_regionBox == null)
        {
            _regionBox = new Rectangle { StrokeThickness = 1.5, StrokeDashArray = [4, 3], IsHitTestVisible = false };
            _regionBox.SetResourceReference(Shape.StrokeProperty, "Accent");
            _regionBox.Fill = Frozen(Color.FromArgb(0x26, 0x00, 0x78, 0xD7));
            Panel.SetZIndex(_regionBox, 10);
        }
        if (!_canvas.Children.Contains(_regionBox)) _canvas.Children.Add(_regionBox);
        Canvas.SetLeft(_regionBox, r.X);
        Canvas.SetTop(_regionBox, r.Y);
        _regionBox.Width = r.Width;
        _regionBox.Height = r.Height;
    }

    private void HideRegionBox()
    {
        if (_regionBox != null) _canvas.Children.Remove(_regionBox);
    }

    private void FinishRegionDrag(Point end)
    {
        var r = new Rect(_regionStart, end);
        EndDrag();
        // 너무 작거나 쪽에 닿지 않으면 다시 끌 수 있게 캡처 모드를 유지한다.
        if (r.Width < MinRegionSide || r.Height < MinRegionSide || PartsIn(r).Count == 0) return;
        CancelRegionCapture();
        RegionSelected?.Invoke(r);
    }

    // ---------- 그림 만들기 ----------

    /// <summary>그림에 넣을 쪽 하나. Page: 쪽 전체의 자리, Area: 그 가운데 잘라 낼 부분(같은 좌표계).</summary>
    private readonly record struct Part(int Index, Rect Page, Rect Area);

    /// <summary>캔버스 네모에 걸친 쪽과 걸친 부분.</summary>
    private List<Part> PartsIn(Rect canvasRect)
    {
        var parts = new List<Part>();
        if (_doc == null || _tops.Length == 0) return parts;
        int firstRow = RowAt(canvasRect.Top), lastRow = RowAt(canvasRect.Bottom);
        for (int i = _layout.FirstPage(firstRow); i <= _layout.LastPage(lastRow); i++)
        {
            var page = new Rect(PageLeft(i), _tops[i], PageW(i), PageH(i));
            var area = Rect.Intersect(page, canvasRect);
            if (area.IsEmpty || area.Width < 1 || area.Height < 1) continue;
            parts.Add(new Part(i, page, area));
        }
        return parts;
    }

    /// <summary>
    /// 캔버스 좌표의 네모를 그림으로 만든다. 두 쪽이나 위아래 쪽에 걸치면 함께 담는다. 쪽에 닿지 않으면 null.
    /// 해상도는 100% 확대 기준 200 DPI 와 지금 화면 해상도 가운데 큰 쪽이고, 메모리 상한을 넘지 않는다.
    /// </summary>
    public async Task<BitmapSource?> RenderRegionAsync(Rect canvasRect)
    {
        var doc = _doc;
        if (doc == null) return null;
        var parts = PartsIn(canvasRect);
        if (parts.Count == 0) return null;
        var bounds = parts[0].Area;
        foreach (var p in parts) bounds.Union(p.Area);
        double wanted = Math.Max(VisualTreeHelper.GetDpi(this).DpiScaleX, ImageExport.DefaultDpi / (96 * _zoom));
        double scale = ImageExport.LimitScale(bounds.Width, bounds.Height, wanted);
        return await ComposeAsync(doc, parts, bounds, scale, 96 * scale / _zoom);
    }

    /// <summary>쪽 전체를 그림으로 만든다(보기 회전 반영, 기본 200 DPI).</summary>
    public async Task<BitmapSource?> RenderPageImageAsync(int page, double dpi = ImageExport.DefaultDpi)
    {
        var doc = _doc;
        if (doc == null || page < 0 || page >= doc.PageCount) return null;
        var (w, h) = Dim(page);
        var (pw, ph) = ImageExport.PagePixelSize(w, h, dpi);
        var whole = new Rect(0, 0, pw, ph);
        return await ComposeAsync(doc, [new Part(page, whole, whole)], whole, 1, pw * 72 / w);
    }

    /// <summary>부분마다 PDFium 으로 그려 한 장에 모은다. scale: 픽셀/좌표 단위. dpi: 그림 파일에 적을 해상도.</summary>
    private async Task<BitmapSource?> ComposeAsync(PdfDocument doc, List<Part> parts, Rect bounds, double scale, double dpi)
    {
        int rotation = _rotation;
        var annotations = _annotations.ToArray();
        int outW = Math.Max(1, (int)Math.Floor(bounds.Width * scale + 1e-6));
        int outH = Math.Max(1, (int)Math.Floor(bounds.Height * scale + 1e-6));
        var visual = new DrawingVisual();
        var rendered = new List<(BitmapSource Image, Int32Rect Crop, Int32Rect Full, int Page)>();

        foreach (var part in parts)
        {
            int fullW = Math.Max(1, (int)Math.Round(part.Page.Width * scale));
            int fullH = Math.Max(1, (int)Math.Round(part.Page.Height * scale));
            int x = Math.Clamp((int)Math.Round((part.Area.X - part.Page.X) * scale), 0, fullW - 1);
            int y = Math.Clamp((int)Math.Round((part.Area.Y - part.Page.Y) * scale), 0, fullH - 1);
            int w = Math.Clamp((int)Math.Round(part.Area.Width * scale), 1, fullW - x);
            int h = Math.Clamp((int)Math.Round(part.Area.Height * scale), 1, fullH - y);
            var bmp = await doc.RenderRegionAsync(part.Index, fullW, fullH, x, y, w, h, rotation);
            try
            {
                var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bmp.Pixels, bmp.Stride);
                image.Freeze();
                rendered.Add((image, new Int32Rect(x, y, w, h), new Int32Rect(0, 0, fullW, fullH), part.Index));
            }
            finally { bmp.Dispose(); }
        }
        if (_doc != doc) return null;               // 그리는 사이 탭이 바뀌었다(쪽 크기를 더 읽을 수 없다)

        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, outW, outH));
            for (int i = 0; i < parts.Count; i++)
            {
                var (image, crop, full, page) = rendered[i];
                var dest = new Rect(Math.Round((parts[i].Area.X - bounds.X) * scale), Math.Round((parts[i].Area.Y - bounds.Y) * scale), crop.Width, crop.Height);
                dc.DrawImage(image, dest);

                var (ptW, ptH) = doc.PageSizes[page];
                var (dispW, dispH) = PageRotation.DisplaySize(rotation, ptW, ptH);
                double kx = full.Width / dispW, ky = full.Height / dispH;
                dc.PushClip(new RectangleGeometry(dest));
                foreach (var a in annotations.Where(a => a.Page == page))
                    foreach (var n in a.Rects)
                    {
                        var t = n.ToPoints(ptW, ptH);
                        var (x1, y1) = PageRotation.ToDisplay(rotation, ptW, ptH, t.X, t.Y);
                        var (x2, y2) = PageRotation.ToDisplay(rotation, ptW, ptH, t.Right, t.Bottom);
                        var r = new Rect(new Point(x1 * kx, y1 * ky), new Point(x2 * kx, y2 * ky));
                        r.Offset(dest.X - crop.X, dest.Y - crop.Y);
                        dc.DrawRectangle(BrushOf(a.Color), null, r);
                    }
                dc.Pop();
            }
        }

        var target = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[outW * 4 * outH];
        target.CopyPixels(pixels, outW * 4, 0);
        var result = BitmapSource.Create(outW, outH, dpi, dpi, PixelFormats.Bgr32, null, pixels, outW * 4);
        result.Freeze();
        return result;
    }
}
