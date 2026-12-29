using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

public enum ZoomMode { Custom, FitWidth, FitPage }

/// <summary>
/// 연속 스크롤 페이지 보기. 전체 높이는 쪽 크기로 미리 계산하고, 보이는 줄(+앞뒤 1줄)만 화면 요소와 비트맵을 만든다.
/// 한 줄에는 쪽 하나, 두 쪽 보기에서는 쪽 둘이 놓인다(<see cref="SpreadLayout"/>).
/// </summary>
public sealed partial class PagesView : ScrollViewer
{
    private const double Margin_ = 16, Gap = 12;
    private const double SpreadGap = 8;       // 두 쪽 사이(책등) 간격. 확대해도 같다
    private const int MaxPixelSide = 8000;     // P0 상한. 넘으면 타일 그리기 도입 예정
    public const double MinZoom = 0.1, MaxZoom = 8.0;

    /// <summary>화면 밖으로 나간 쪽 그림을 들고 있는 바이트 예산. 위아래로 오가며 읽을 때 다시 그리지 않게 한다.</summary>
    public const long RenderCacheBudgetBytes = 192L * 1024 * 1024;

    // 쪽 테두리 색. 쪽마다 새로 만들지 않고 얼려 둔 하나를 함께 쓴다.
    private static readonly Brush FrameBorderBrush = CreateFrozenBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>그림 캐시 키: 쪽 번호, 그린 픽셀 크기, 보기 회전.</summary>
    internal readonly record struct PageKey(int Page, int Width, int Height, int Rotation);

    private sealed class Slot
    {
        public required Border Frame;
        public required Image Image;
        public required Canvas Overlay;        // 편집·강조(포인트 좌표)
        public MarksElement? InkLayer;          // 손글씨(그리는 중인 획 포함)
        public double RenderedScale;           // 지금 비트맵을 그린 배율(픽셀/포인트)
        public double RequestedScale;
        public volatile bool Wanted = true;     // 렌더 스레드에서 읽는다
    }

    private readonly Canvas _canvas = new();
    private readonly Dictionary<int, Slot> _slots = [];
    private readonly DispatcherTimer _renderTimer;
    private readonly ByteBudgetLruCache<PageKey, BitmapSource> _cache = new(RenderCacheBudgetBytes);
    private bool _layoutQueued;                 // 배치 마무리(스크롤 위치·보이는 쪽)를 미뤄 둔 상태
    private bool _hasAnchor;
    private int _anchorPage;
    private double _anchorFrac;
    private PdfDocument? _doc;
    private double[] _tops = [];               // 각 쪽 위쪽 위치(DIP)
    private double[] _rowTops = [], _rowHeights = [];
    private SpreadLayout _layout;              // 지금 배치에 쓴 짝짓기(배치를 다시 할 때만 바뀐다)
    private bool _twoPage, _showCover = true;
    private double _zoom = 1.0;
    private int _currentPage = -1;
    private int _gotoPage = -1;                 // 직접 이동한 쪽. 그 위치에 있는 동안은 지금 쪽으로 친다
    private double _gotoOffset;

    public event EventHandler? CurrentPageChanged;
    public event EventHandler? ZoomChanged;

    public PagesView()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        SetResourceReference(BackgroundProperty, "Desk");
        Focusable = true;
        Content = _canvas;
        InitTextMouse();
        InitAnnotations();
        InitRegionCapture();
        _renderTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => { _renderTimer!.Stop(); RequestRenders(); }, Dispatcher);
        _renderTimer.Stop();
        ScrollChanged += (_, e) =>
        {
            HideMemoTip();
            if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
            {
                if (Mode != ZoomMode.Custom) { ApplyFit(keepAnchor: true); return; }
                Relayout(keepAnchor: true);
                return;
            }
            UpdateVisible();
        };
    }

    /// <summary>화면에 만든 쪽 가운데 아직 그림이 없는 것이 있다.</summary>
    internal bool HasPendingRender => _slots.Values.Any(s => s.Image.Source == null);

    /// <summary>그림 캐시에 들어 있는 쪽 수와 바이트(시험·점검용).</summary>
    internal int CachedPageCount => _cache.Count;
    internal long CachedBytes => _cache.TotalBytes;
    internal IReadOnlyList<PageKey> CachedKeys => _cache.Keys.ToList();
    internal int RenderRequestCount { get; private set; }     // 렌더 스레드에 실제로 그리기를 맡긴 횟수

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _renderTimer.Stop();
        _renderTimer.Start();                    // 새 배율로 다시 그린다
    }

    private int _rotation;                       // 보기 회전(시계 방향 90도 단위, 0-3)

    /// <summary>보기 회전. 원본 PDF 는 바뀌지 않는다.</summary>
    public int Rotation => _rotation;

    public void SetRotation(int quarterTurns)
    {
        int r = PageRotation.Normalize(quarterTurns);
        if (r == _rotation) return;
        CancelRegionCapture();
        _rotation = r;
        _cache.Clear();
        foreach (var s in _slots.Values)
        {
            s.RenderedScale = 0;
            s.RequestedScale = 0;
            s.Image.Source = null;               // 방향이 다른 그림을 늘려 보이지 않도록 새로 그릴 때까지 비운다
        }
        if (Mode != ZoomMode.Custom) ApplyFit(keepAnchor: true); else Relayout(keepAnchor: true);
    }

    /// <summary>회전 전 쪽의 글자·링크 네모를 보이는(회전한) 쪽 위의 네모로 바꾼다. 단위는 포인트.</summary>
    private Rect DisplayRect(int page, TextRect r)
    {
        var (w, h) = _doc!.PageSizes[page];
        var (x1, y1) = PageRotation.ToDisplay(_rotation, w, h, r.X, r.Y);
        var (x2, y2) = PageRotation.ToDisplay(_rotation, w, h, r.Right, r.Bottom);
        return new Rect(new Point(x1, y1), new Point(x2, y2));
    }

    public PdfDocument? Document => _doc;
    public int PageCount => _doc?.PageCount ?? 0;
    public int CurrentPage => _currentPage;
    public double Zoom => _zoom;
    public ZoomMode Mode { get; private set; } = ZoomMode.FitWidth;

    // ---------- 두 쪽 보기 ----------

    public bool TwoPage => _twoPage;
    public bool ShowCover => _showCover;

    /// <summary>두 쪽 보기와 표지 따로 두기. 바꾸면 보던 쪽이 있는 줄로 옮긴다.</summary>
    public void SetSpread(bool twoPage, bool showCover)
    {
        if (twoPage == _twoPage && showCover == _showCover) return;
        bool moves = twoPage || _twoPage;        // 한 쪽 보기에서 표지 선택만 바꾸면 화면은 그대로다
        int page = _currentPage;
        _twoPage = twoPage;
        _showCover = showCover;
        if (!moves || _doc == null) return;
        CancelRegionCapture();
        _gotoPage = -1;
        if (Mode != ZoomMode.Custom) ApplyFit(keepAnchor: true); else Relayout(keepAnchor: true);
        FlushLayout();
        if (page >= 0) GoToPage(page);
    }

    /// <summary>지금 줄에 놓인 첫 쪽과 쪽 수(0부터). 문서가 없으면 쪽 수 0.</summary>
    public (int First, int Count) CurrentRow
    {
        get
        {
            if (_doc == null || _layout.PageCount == 0) return (0, 0);
            int row = _layout.RowOf(Math.Max(0, _currentPage));
            return (_layout.FirstPage(row), _layout.PagesInRow(row));
        }
    }

    public bool CanStep(int direction)
    {
        if (_doc == null || _layout.PageCount == 0 || _currentPage < 0) return false;
        int row = _layout.RowOf(_currentPage) + Math.Sign(direction);
        return row >= 0 && row < _layout.RowCount;
    }

    /// <summary>이전·다음 쪽. 두 쪽 보기에서는 한 줄(펼침)씩 넘긴다.</summary>
    public void StepPage(int direction)
    {
        if (_doc == null || _layout.PageCount == 0) return;
        if (!_twoPage) { GoToPage(_currentPage + direction); return; }
        int row = Math.Clamp(_layout.RowOf(Math.Max(0, _currentPage)) + direction, 0, _layout.RowCount - 1);
        GoToPage(_layout.FirstPage(row));
    }

    public void SetDocument(PdfDocument? doc)
    {
        CancelRegionCapture();
        CancelStroke();                          // 그리던 획이 새 문서에 붙지 않게
        _beforeErase = null;
        _doc = doc;
        _cache.Clear();
        PixelBufferPool.Clear();
        _hasAnchor = false;
        foreach (var s in _slots.Values) s.Wanted = false;
        _slots.Clear();
        _canvas.Children.Clear();
        _currentPage = -1;
        _gotoPage = -1;
        _annotations = [];
        _ink = [];
        _textEdits = [];
        _history = new EditHistory<PageMarks>();
        HideMemoTip();
        ResetText();
        ScrollToVerticalOffset(0);
        ScrollToHorizontalOffset(0);
        if (Mode == ZoomMode.Custom) Relayout(false); else ApplyFit(false);
        FlushLayout();                           // 문서를 새로 열 때만 바로 마무리한다
    }

    // ---------- 확대 ----------

    public void SetZoom(double zoom)
    {
        Mode = ZoomMode.Custom;
        SetZoomCore(Math.Clamp(zoom, MinZoom, MaxZoom), keepAnchor: true);
    }

    public void SetMode(ZoomMode mode)
    {
        Mode = mode;
        if (mode != ZoomMode.Custom) ApplyFit(keepAnchor: true);
    }

    private void ApplyFit(bool keepAnchor)
    {
        if (_doc == null || _doc.PageCount == 0 || ViewportWidth <= 0) { Relayout(keepAnchor); return; }
        var (pw, ph, gap) = FitSize(Math.Max(0, _currentPage));
        double w = pw * 96 / 72, h = ph * 96 / 72;
        double availW = Math.Max(50, ViewportWidth - 2 * Margin_ - 2 - gap);
        double availH = Math.Max(50, ViewportHeight - 2 * Margin_);
        // 지금 보고 있는 줄 기준. 가로 쪽이 섞여 있으면 그 쪽만 넘치고 가로 스크롤이 생긴다.
        double z = Mode == ZoomMode.FitWidth ? availW / w : Math.Min(availW / w, availH / h);
        SetZoomCore(Math.Clamp(z, MinZoom, MaxZoom), keepAnchor);
    }

    /// <summary>
    /// 맞춤 확대의 기준 크기(포인트)와 확대하지 않는 간격(DIP). 두 쪽 보기에서 혼자인 쪽(표지·마지막 쪽)은
    /// 두 쪽 너비로 친다. 그래야 표지에서 맞춘 확대가 다음 펼침에서 넘치지 않는다.
    /// </summary>
    private (double W, double H, double Gap) FitSize(int page)
    {
        var spread = new SpreadLayout(_doc!.PageCount, _twoPage, _showCover);
        int row = spread.RowOf(page);
        var (w, h) = Dim(spread.FirstPage(row));
        if (!_twoPage || _doc.PageCount < 2) return (w, h, 0);
        if (spread.PagesInRow(row) < 2) return (w * 2, h, SpreadGap);
        var (w2, h2) = Dim(spread.LastPage(row));
        return (w + w2, Math.Max(h, h2), SpreadGap);
    }

    private void SetZoomCore(double zoom, bool keepAnchor)
    {
        bool changed = Math.Abs(zoom - _zoom) > 1e-6;
        _zoom = zoom;
        Relayout(keepAnchor);
        if (changed) ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1));
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    // ---------- 배치 ----------

    /// <summary>회전한 뒤 쪽의 가로·세로(포인트).</summary>
    private (double W, double H) Dim(int i)
    {
        var (w, h) = _doc!.PageSizes[i];
        return PageRotation.DisplaySize(_rotation, w, h);
    }

    private double PageW(int i) => Dim(i).W * 96 / 72 * _zoom;
    private double PageH(int i) => Dim(i).H * 96 / 72 * _zoom;

    /// <summary>
    /// 쪽 위치·전체 높이를 다시 계산한다. 스크롤 위치 맞추기와 보이는 쪽 갱신은 화면 그리기 직전에 한 번만 한다
    /// (Ctrl+휠을 연달아 돌려도 레이아웃을 매번 강제로 돌리지 않는다).
    /// </summary>
    private void Relayout(bool keepAnchor)
    {
        if (_doc == null) { _canvas.Width = _canvas.Height = 0; _hasAnchor = false; return; }
        if (_drag == Drag.Region) EndDrag();      // 배치가 바뀌면 끌던 네모의 좌표가 어긋난다. 다시 끌게 한다

        // 기준점: 화면 맨 위에 걸친 줄의 첫 쪽과 그 줄 안의 비율. 마무리 전에 또 바뀌면 처음 잡은 기준점을 그대로 쓴다.
        if (!keepAnchor) _hasAnchor = false;
        else if (!_layoutQueued)
        {
            _hasAnchor = false;
            if (_tops.Length == _doc.PageCount && _tops.Length > 0)
            {
                int row = RowAt(VerticalOffset);
                _anchorPage = _layout.FirstPage(row);
                double h = _rowHeights[row];              // 바뀌기 전 높이
                _anchorFrac = h > 0 ? (VerticalOffset - _rowTops[row]) / h : 0;
                _hasAnchor = true;
            }
        }

        int n = _doc.PageCount;
        _layout = new SpreadLayout(n, _twoPage, _showCover);
        int rows = _layout.RowCount;
        _tops = new double[n];
        _rowTops = new double[rows];
        _rowHeights = new double[rows];
        double y = Margin_, maxW = 0;
        for (int r = 0; r < rows; r++)
        {
            int first = _layout.FirstPage(r), last = _layout.LastPage(r);
            double rowHeight = 0;
            for (int i = first; i <= last; i++) rowHeight = Math.Max(rowHeight, PageH(i));
            _rowTops[r] = y;
            _rowHeights[r] = rowHeight;
            for (int i = first; i <= last; i++) _tops[i] = y + (rowHeight - PageH(i)) / 2;   // 낮은 쪽은 줄 가운데
            maxW = Math.Max(maxW, RowWidth(r));
            y += rowHeight + Gap;
        }
        _canvas.Height = n > 0 ? y - Gap + Margin_ : 0;
        _canvas.Width = Math.Max(maxW + 2 * Margin_, Math.Max(0, ViewportWidth - 1));

        foreach (var (i, s) in _slots) PlaceSlot(i, s);

        _renderTimer.Stop();
        _renderTimer.Start();                    // 확대가 멈추면 새로 그린다(그동안은 늘린 비트맵)
        if (_layoutQueued) return;
        _layoutQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, FinishLayout);
    }

    private void FinishLayout()
    {
        if (!_layoutQueued) return;
        _layoutQueued = false;
        if (_doc == null || _tops.Length == 0) return;
        if (_hasAnchor && _anchorPage < _tops.Length)
        {
            int row = _layout.RowOf(_anchorPage);
            ScrollToVerticalOffset(_rowTops[row] + _anchorFrac * _rowHeights[row]);
        }
        _hasAnchor = false;
        UpdateVisible();
    }

    /// <summary>미뤄 둔 배치 마무리를 지금 한다. 바로 이어서 위치를 읽거나 옮겨야 할 때만 쓴다.</summary>
    private void FlushLayout()
    {
        if (!_layoutQueued) return;
        UpdateLayout();
        FinishLayout();
    }

    private void PlaceSlot(int i, Slot s)
    {
        double w = PageW(i), h = PageH(i);
        s.Frame.Width = w; s.Frame.Height = h;
        double k = 96.0 / 72.0 * _zoom;
        // 겹침 층은 회전 전 쪽 좌표(포인트)로 그리고, 회전·확대는 변환으로 맞춘다.
        var (pw, ph) = _doc!.PageSizes[i];
        var (ox, oy) = PageRotation.ToDisplay(_rotation, pw, ph, 0, 0);
        var (ax, ay) = PageRotation.ToDisplay(_rotation, pw, ph, 1, 0);
        var (bx, by) = PageRotation.ToDisplay(_rotation, pw, ph, 0, 1);
        s.Overlay.RenderTransform = new MatrixTransform(new Matrix((ax - ox) * k, (ay - oy) * k, (bx - ox) * k, (by - oy) * k, ox * k, oy * k));
        Canvas.SetLeft(s.Frame, PageLeft(i));
        Canvas.SetTop(s.Frame, _tops[i]);
    }

    private double RowWidth(int row)
    {
        int first = _layout.FirstPage(row), last = _layout.LastPage(row);
        double w = PageW(first);
        for (int i = first + 1; i <= last; i++) w += SpreadGap + PageW(i);
        return w;
    }

    /// <summary>쪽의 왼쪽 위치(DIP). 화면 너비 안에 들어가는 줄은 화면 가운데, 넘치는 줄은 왼쪽 여백부터(가로 스크롤).</summary>
    private double PageLeft(int i)
    {
        int row = _layout.RowOf(i);
        double rowW = RowWidth(row);
        double left = (Math.Max(ViewportWidth, rowW + 2 * Margin_) - rowW) / 2;
        for (int p = _layout.FirstPage(row); p < i; p++) left += PageW(p) + SpreadGap;
        return left;
    }

    /// <summary>세로 위치 y 에 있는 줄(사이 간격이면 아래 줄).</summary>
    private int RowAt(double y)
    {
        int lo = 0, hi = _rowTops.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_rowTops[mid] <= y + Gap) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>화면 위치에 있는 쪽. 두 쪽 줄에서는 책등을 기준으로 왼쪽·오른쪽을 고른다.</summary>
    private int PageAtPoint(Point onCanvas)
    {
        int row = RowAt(onCanvas.Y);
        int first = _layout.FirstPage(row), last = _layout.LastPage(row);
        return last > first && onCanvas.X >= PageLeft(last) - SpreadGap / 2 ? last : first;
    }

    private void UpdateVisible()
    {
        if (_doc == null || _tops.Length == 0) return;
        int firstRow = RowAt(VerticalOffset), lastRow = RowAt(VerticalOffset + ViewportHeight);
        int keepFrom = _layout.FirstPage(firstRow - 1), keepTo = _layout.LastPage(Math.Min(_layout.RowCount - 1, lastRow + 1));

        foreach (var i in _slots.Keys.Where(k => k < keepFrom || k > keepTo).ToList())
        {
            _slots[i].Wanted = false;
            _canvas.Children.Remove(_slots[i].Frame);
            _slots.Remove(i);
        }
        bool added = false;
        for (int i = keepFrom; i <= keepTo; i++)
        {
            if (_slots.ContainsKey(i)) continue;
            var img = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var overlay = new Canvas { IsHitTestVisible = false };
            var layers = new Grid();
            layers.Children.Add(img);
            layers.Children.Add(overlay);
            var frame = new Border
            {
                Background = Brushes.White,
                BorderBrush = FrameBorderBrush,
                BorderThickness = new Thickness(0.5),
                Child = layers,
            };
            var s = new Slot { Frame = frame, Image = img, Overlay = overlay };
            _slots[i] = s;
            _canvas.Children.Add(frame);
            PlaceSlot(i, s);
            DrawOverlay(i, s);
            TryUseCached(i, s);
            added = true;
        }
        if (added) { RequestRenders(); LoadVisibleText(); LoadVisibleLinks(); }
        else if (_trimmed) RefreshVisible();     // 창을 내릴 때 놓은 앞뒤 쪽 그림

        if (_gotoPage >= 0 && Math.Abs(VerticalOffset - _gotoOffset) > 1) _gotoPage = -1;
        int cur = _gotoPage >= 0 ? _gotoPage : _layout.FirstPage(RowAt(VerticalOffset + ViewportHeight / 3));
        if (cur != _currentPage) { _currentPage = cur; CurrentPageChanged?.Invoke(this, EventArgs.Empty); }
    }

    // ---------- 그리기 ----------

    private double CurrentScale() => 96.0 / 72.0 * _zoom * VisualTreeHelper.GetDpi(this).DpiScaleX;   // 픽셀/포인트

    /// <summary>쪽 i 를 scale(픽셀/포인트)로 그릴 때의 비트맵 크기.</summary>
    private (int W, int H) PagePixels(int i, double scale)
    {
        var (ptW, ptH) = Dim(i);
        double sc = Math.Min(scale, MaxPixelSide / Math.Max(ptW, ptH));
        return (Math.Max(1, (int)Math.Round(ptW * sc)), Math.Max(1, (int)Math.Round(ptH * sc)));
    }

    /// <summary>방금 만든 쪽에 같은 크기로 그려 둔 그림이 있으면 다시 그리지 않고 쓴다.</summary>
    private bool TryUseCached(int i, Slot s)
    {
        if (_doc == null || s.Image.Source != null) return false;
        double scale = CurrentScale();
        var (pw, ph) = PagePixels(i, scale);
        if (!_cache.TryGet(new PageKey(i, pw, ph, _rotation), out var bmp)) return false;
        s.Image.Source = bmp;
        s.RenderedScale = scale;
        s.RequestedScale = scale;
        return true;
    }

    /// <summary>지금 배율과 맞지 않는 옛 그림(확대·회전·문서가 바뀌기 전 것)을 캐시에서 뺀다.</summary>
    private void PurgeStaleCache(double scale)
    {
        if (_doc == null) { _cache.Clear(); return; }
        var doc = _doc;
        _cache.RemoveWhere(k =>
        {
            if (k.Page >= doc.PageCount || k.Rotation != _rotation) return true;
            var (pw, ph) = PagePixels(k.Page, scale);
            return k.Width != pw || k.Height != ph;
        });
    }

    private void RequestRenders()
    {
        if (_doc == null) return;
        var doc = _doc;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double scale = 96.0 / 72.0 * _zoom * dpi;   // 픽셀/포인트
        PurgeStaleCache(scale);
        // 보이는 쪽 먼저, 그다음 앞뒤 쪽
        int center = Math.Max(0, _currentPage);
        foreach (var (i, s) in _slots.OrderBy(kv => Math.Abs(kv.Key - center)).ToList())
        {
            if (Math.Abs(s.RenderedScale - scale) < 1e-6 || Math.Abs(s.RequestedScale - scale) < 1e-6) continue;
            s.RequestedScale = scale;
            var (pw, ph) = PagePixels(i, scale);
            if (_cache.TryGet(new PageKey(i, pw, ph, _rotation), out var cached))
            {
                s.Image.Source = cached;
                s.RenderedScale = scale;
                continue;
            }
            RenderRequestCount++;
            _ = RenderSlotAsync(doc, i, s, scale, pw, ph, dpi, _rotation);
        }
    }

    private async Task RenderSlotAsync(PdfDocument doc, int index, Slot s, double scale, int pw, int ph, double dpi, int rotation)
    {
        PdfBitmap? bmp;
        try { bmp = await doc.RenderPageAsync(index, pw, ph, () => s.Wanted && rotation == _rotation, rotation: rotation); }
        catch { return; }
        if (bmp == null) return;
        BitmapSource? wb = null;
        try
        {
            if (_doc != doc || rotation != _rotation) return;
            bool slotNeedsIt = s.Wanted && Math.Abs(s.RequestedScale - scale) <= 1e-6;
            bool cacheable = Math.Abs(CurrentScale() - scale) <= 1e-6;
            if (!slotNeedsIt && !cacheable) return;
            // 렌더 스레드가 풀 버퍼에 그려 둔 것을 곧바로 비트맵으로 옮기고 버퍼는 돌려준다(큰 중간 배열을 새로 만들지 않는다).
            var w = new WriteableBitmap(pw, ph, 96 * dpi, 96 * dpi, PixelFormats.Bgr32, null);
            w.WritePixels(new Int32Rect(0, 0, pw, ph), bmp.Pixels, bmp.Stride, 0);
            w.Freeze();
            wb = w;
        }
        finally { bmp.Dispose(); }
        if (wb == null) return;
        // 화면에서 벗어난 쪽도 바로 버리지 않고 예산 안에서 들고 있는다.
        if (Math.Abs(CurrentScale() - scale) <= 1e-6) _cache.Put(new PageKey(index, pw, ph, rotation), wb, (long)pw * ph * 4);
        if (!s.Wanted || Math.Abs(s.RequestedScale - scale) > 1e-6) return;
        s.Image.Source = wb;
        s.RenderedScale = scale;
    }

    // ---------- 쪽 이동 ----------

    public void GoToPage(int index)
    {
        if (_doc == null || _tops.Length == 0) return;
        index = Math.Clamp(index, 0, _tops.Length - 1);
        _gotoPage = -1;
        FlushLayout();                           // 미뤄 둔 배치가 있으면 먼저 마무리해야 이동 위치가 맞다
        ScrollToVerticalOffset(_rowTops[_layout.RowOf(index)] - Margin_ / 2);
        UpdateLayout();
        _gotoPage = index;
        _gotoOffset = VerticalOffset;
        if (_currentPage != index) { _currentPage = index; CurrentPageChanged?.Invoke(this, EventArgs.Empty); }
    }
}
