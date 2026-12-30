using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>글자 고르기, 빈 곳 끌어 화면 옮기기, 찾은 곳 강조.</summary>
public sealed partial class PagesView
{
    private const int TextCacheLimit = 40;

    private static readonly Brush SelectionBrush = Frozen(Color.FromArgb(0x55, 0x00, 0x78, 0xD7));
    private static readonly Brush MatchBrush = Frozen(Color.FromArgb(0x66, 0xFF, 0xD4, 0x00));
    private static readonly Brush CurrentMatchBrush = Frozen(Color.FromArgb(0x88, 0xFF, 0x7A, 0x00));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly Dictionary<int, PageText> _texts = [];
    private readonly HashSet<int> _textLoading = [];

    // 고른 범위: 처음 누른 글자와 지금 글자(둘 다 포함)
    private (int Page, int Index)? _anchor, _focus;
    private readonly Dictionary<int, IReadOnlyList<TextRect>> _selectionRects = [];
    private int _selectionVersion;

    private IReadOnlyList<SearchMatch> _matches = [];
    private SearchMatch? _currentMatch;

    private enum Drag { None, Select, Pan, Region, Ink, Erase, TextBox }
    private Drag _drag;
    private Point _dragStart, _dragOffset;
    private bool _moved;
    private DispatcherTimer? _autoScroll;

    public bool HasSelection => _anchor != null && _focus != null;

    private void InitTextMouse()
    {
        _canvas.Background = Brushes.Transparent;
        _canvas.MouseLeftButtonDown += OnDown;
        _canvas.MouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || _drag is Drag.Region or Drag.Ink or Drag.Erase or Drag.TextBox) return;
            StartDrag(Drag.Pan, e);
            e.Handled = true;
        };
        _canvas.MouseMove += OnMove;
        _canvas.MouseUp += (_, e) =>
        {
            if (_drag == Drag.None) return;
            if (_drag == Drag.Region)
            {
                if (e.ChangedButton == MouseButton.Left) FinishRegionDrag(e.GetPosition(_canvas));
                e.Handled = true;
                return;
            }
            if (_drag is Drag.Ink or Drag.Erase or Drag.TextBox)
            {
                e.Handled = true;
                if (e.ChangedButton != MouseButton.Left) return;
                bool textBox = _drag == Drag.TextBox;
                var from = _regionStart;
                var to = e.GetPosition(_canvas);
                EndDrag();                        // 획·지우개는 여기서 마무리한다
                if (textBox) _ = ReplaceTextInAsync(from, to);
                return;
            }
            bool click = !_moved && e.ChangedButton == MouseButton.Left;
            EndDrag();
            e.Handled = true;
            var press = _pressLink;
            _pressLink = null;
            if (click && press != null && LinkAt(e.GetPosition(_canvas)) == press) LinkActivated?.Invoke(press);
        };
        _canvas.LostMouseCapture += (_, _) => EndDrag();
    }

    private void ResetText()
    {
        EndDrag();
        _texts.Clear();
        _textLoading.Clear();
        _links.Clear();
        _linksLoading.Clear();
        _pressLink = null;
        _anchor = _focus = null;
        _selectionRects.Clear();
        _selectionVersion++;
        _matches = [];
        _currentMatch = null;
        _citationTimer?.Stop();
        _citationPage = -1;
        _citationRects = [];
    }

    private async void LoadVisibleText()
    {
        var doc = _doc;
        if (doc == null) return;
        foreach (int i in _slots.Keys.ToList())
        {
            if (_texts.ContainsKey(i) || !_textLoading.Add(i)) continue;
            try
            {
                var text = await doc.GetPageTextAsync(i);
                if (_doc != doc) return;
                if (_texts.Count >= TextCacheLimit)
                    foreach (var k in _texts.Keys.Where(k => !_slots.ContainsKey(k)).ToList()) _texts.Remove(k);
                _texts[i] = text;
            }
            catch { /* 글자를 못 읽는 쪽은 고르기만 안 된다 */ }
            finally { if (_doc == doc) _textLoading.Remove(i); }
        }
    }

    // ---------- 마우스 ----------

    /// <summary>화면 위치가 어느 쪽의 어디인지(포인트). nearest 면 쪽 밖이어도 가장 가까운 쪽.</summary>
    private bool TryLocate(Point onCanvas, bool nearest, out int page, out Point pt)
    {
        page = -1;
        pt = default;
        if (_doc == null || _tops.Length == 0) return false;
        int i = PageAtPoint(onCanvas);
        if (!_slots.TryGetValue(i, out var s)) return false;
        double x = onCanvas.X - Canvas.GetLeft(s.Frame), y = onCanvas.Y - _tops[i];
        if (!nearest && (x < 0 || y < 0 || x > PageW(i) || y > PageH(i))) return false;
        double k = 96.0 / 72.0 * _zoom;
        page = i;
        var (pw, ph) = _doc.PageSizes[i];
        var (px, py) = PageRotation.ToPage(_rotation, pw, ph, x / k, y / k);   // 회전 전 쪽 좌표로
        pt = new Point(px, py);
        return true;
    }

    // ---------- 링크 ----------

    private readonly Dictionary<int, IReadOnlyList<PageLink>> _links = [];
    private readonly HashSet<int> _linksLoading = [];
    private PageLink? _pressLink;

    /// <summary>링크를 눌렀다 뗐을 때(끌지 않고).</summary>
    public event Action<PageLink>? LinkActivated;

    private async void LoadVisibleLinks()
    {
        var doc = _doc;
        if (doc == null) return;
        foreach (int i in _slots.Keys.ToList())
        {
            if (_links.ContainsKey(i) || !_linksLoading.Add(i)) continue;
            try
            {
                var links = await doc.GetPageLinksAsync(i);
                if (_doc != doc) return;
                if (_links.Count >= TextCacheLimit)
                    foreach (var k in _links.Keys.Where(k => !_slots.ContainsKey(k)).ToList()) _links.Remove(k);
                _links[i] = links;
            }
            catch { /* 링크를 못 읽는 쪽은 링크만 안 눌린다 */ }
            finally { if (_doc == doc) _linksLoading.Remove(i); }
        }
    }

    private PageLink? LinkAt(Point onCanvas)
    {
        if (!TryLocate(onCanvas, nearest: false, out int page, out var pt) || !_links.TryGetValue(page, out var links)) return null;
        return PageLink.HitTest(links, pt.X, pt.Y);
    }

    private (int Page, int Index)? CharAt(Point onCanvas, bool nearest)
    {
        if (!TryLocate(onCanvas, nearest, out int page, out var pt) || !_texts.TryGetValue(page, out var text)) return null;
        int i = nearest ? text.Nearest(pt.X, pt.Y) : text.HitTest(pt.X, pt.Y);
        return i < 0 ? null : (page, i);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        HideMemoTip();
        if (IsRegionCapturing)
        {
            StartRegionDrag(e);
            e.Handled = true;
            return;
        }
        if (Tool != EditTool.None)
        {
            ClearSelection();
            _pressLink = null;
            OnToolDown(e);
            e.Handled = true;
            return;
        }
        var hit = CharAt(e.GetPosition(_canvas), nearest: false);
        _pressLink = LinkAt(e.GetPosition(_canvas));
        ClearSelection();
        if (hit != null)
        {
            _anchor = hit;
            StartDrag(Drag.Select, e);
        }
        else StartDrag(Drag.Pan, e);
        e.Handled = true;
    }

    private void StartDrag(Drag kind, MouseButtonEventArgs e)
    {
        _drag = kind;
        _moved = false;
        _dragStart = e.GetPosition(this);
        _dragOffset = new Point(HorizontalOffset, VerticalOffset);
        _canvas.CaptureMouse();
        if (kind is Drag.Select or Drag.Region or Drag.TextBox)
        {
            _autoScroll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) => AutoScroll(), Dispatcher);
            _autoScroll.Start();
        }
    }

    private void EndDrag()
    {
        if (_drag == Drag.None) return;
        // 글자를 누르기만 했으면 아무것도 고르지 않는다.
        if (_drag == Drag.Select && !_moved) _anchor = null;
        var ended = _drag;
        if (ended is Drag.Region or Drag.TextBox) HideRegionBox();
        _drag = Drag.None;
        _autoScroll?.Stop();
        _canvas.ReleaseMouseCapture();
        _canvas.Cursor = IsRegionCapturing ? Cursors.Cross : ToolCursor();
        if (ended == Drag.Ink) EndStroke();
        else if (ended == Drag.Erase) EndErase();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_drag is Drag.Region or Drag.TextBox) { UpdateRegionBox(e.GetPosition(_canvas)); return; }
        if (_drag == Drag.Ink) { ContinueStroke(e.GetPosition(_canvas)); return; }
        if (_drag == Drag.Erase) { EraseAt(e.GetPosition(_canvas)); return; }
        if (_drag == Drag.None)
        {
            if (IsRegionCapturing) { _canvas.Cursor = Cursors.Cross; return; }
            if (Tool != EditTool.None) { _canvas.Cursor = ToolCursor(); return; }
            var pos = e.GetPosition(_canvas);
            _canvas.Cursor = LinkAt(pos) != null ? Cursors.Hand
                : CharAt(pos, nearest: false) != null ? Cursors.IBeam : null;
            UpdateMemoTip(pos);
            return;
        }
        var now = e.GetPosition(this);
        if (!_moved && Math.Abs(now.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(now.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _moved = true;
        if (_drag == Drag.Pan)
        {
            _canvas.Cursor = Cursors.SizeAll;
            ScrollToHorizontalOffset(_dragOffset.X - (now.X - _dragStart.X));
            ScrollToVerticalOffset(_dragOffset.Y - (now.Y - _dragStart.Y));
        }
        else ExtendSelection(e.GetPosition(_canvas));
    }

    // 화면 위아래 끝을 넘겨 끌면 따라 스크롤한다.
    private void AutoScroll()
    {
        if (_drag is not (Drag.Region or Drag.TextBox) && (_drag != Drag.Select || !_moved)) return;
        var p = Mouse.GetPosition(this);
        double over = p.Y < 0 ? p.Y : p.Y > ViewportHeight ? p.Y - ViewportHeight : 0;
        if (over == 0) return;
        ScrollToVerticalOffset(VerticalOffset + Math.Clamp(over, -80, 80));
        UpdateLayout();
        if (_drag is Drag.Region or Drag.TextBox) UpdateRegionBox(Mouse.GetPosition(_canvas));
        else ExtendSelection(Mouse.GetPosition(_canvas));
    }

    private void ExtendSelection(Point onCanvas)
    {
        var hit = CharAt(onCanvas, nearest: true);
        if (hit == null || hit == _focus) return;
        _focus = hit;
        _ = UpdateSelectionRectsAsync();
    }

    // ---------- 선택 ----------

    private ((int Page, int Index) From, (int Page, int Index) To) Range()
    {
        var a = _anchor!.Value;
        var b = _focus!.Value;
        return a.CompareTo(b) <= 0 ? (a, b) : (b, a);
    }

    private static (int Start, int Count) RangeOnPage(int page, (int Page, int Index) from, (int Page, int Index) to)
    {
        int start = page == from.Page ? from.Index : 0;
        int count = page == to.Page ? to.Index - start + 1 : int.MaxValue;
        return (start, count);
    }

    public void ClearSelection()
    {
        _anchor = _focus = null;
        _selectionVersion++;
        if (_selectionRects.Count == 0) return;
        _selectionRects.Clear();
        DrawOverlays();
    }

    private async Task UpdateSelectionRectsAsync()
    {
        var doc = _doc;
        if (doc == null || !HasSelection) return;
        int version = ++_selectionVersion;
        var (from, to) = Range();
        var rects = new Dictionary<int, IReadOnlyList<TextRect>>();
        try
        {
            // 화면에 있는 쪽만 구한다. 나머지는 보일 때 DrawOverlay 가 다시 부른다.
            foreach (int p in _slots.Keys.Where(p => p >= from.Page && p <= to.Page).ToList())
            {
                var (start, count) = RangeOnPage(p, from, to);
                rects[p] = await doc.GetTextRectsAsync(p, start, count == int.MaxValue ? -1 : count);
                if (version != _selectionVersion || _doc != doc) return;
            }
        }
        catch { return; }
        _selectionRects.Clear();
        foreach (var (p, r) in rects) _selectionRects[p] = r;
        DrawOverlays();
    }

    /// <summary>고른 글자. 없으면 빈 문자열.</summary>
    public async Task<string> GetSelectedTextAsync()
    {
        var doc = _doc;
        if (doc == null || !HasSelection) return "";
        var (from, to) = Range();
        var sb = new StringBuilder();
        for (int p = from.Page; p <= to.Page; p++)
        {
            var (start, count) = RangeOnPage(p, from, to);
            if (p > from.Page) sb.Append("\r\n");
            sb.Append(await doc.GetTextAsync(p, start, count));
        }
        return sb.ToString();
    }

    // ---------- 찾기 강조 ----------

    public void SetMatches(IReadOnlyList<SearchMatch> matches, SearchMatch? current)
    {
        _matches = matches;
        _currentMatch = current;
        DrawOverlays();
    }

    /// <summary>찾은 곳이 화면에 보이게 옮긴다.</summary>
    public void ShowMatch(SearchMatch match)
    {
        if (_doc == null || match.PageIndex >= _tops.Length) return;
        if (match.Rects.Count == 0) { GoToPage(match.PageIndex); return; }
        var r = DisplayRect(match.PageIndex, match.Rects[0]);
        double k = 96.0 / 72.0 * _zoom;
        double top = _tops[match.PageIndex] + r.Y * k, bottom = top + r.Height * k;
        if (top < VerticalOffset + 50 || bottom > VerticalOffset + ViewportHeight - 10)   // 위쪽은 찾기 막대 자리
            ScrollToVerticalOffset(top - ViewportHeight / 3);
        double left = PageLeft(match.PageIndex) + r.X * k, right = left + r.Width * k;
        if (left < HorizontalOffset || right > HorizontalOffset + ViewportWidth)
            ScrollToHorizontalOffset(left - ViewportWidth / 3);
        UpdateLayout();
    }

    private void DrawOverlays()
    {
        foreach (var (i, s) in _slots) DrawOverlay(i, s, requestSelection: false);
    }

    private void DrawOverlay(int page, Slot s, bool requestSelection = true)
    {
        s.Overlay.Children.Clear();
        // 아래부터: 문구 편집, 글자 형광펜, 손글씨, 찾기, 선택.
        if (_textEdits.Any(t => t.Page == page) && _doc != null)
        {
            var (w, h) = _doc.PageSizes[page];
            s.Overlay.Children.Add(new MarksElement(dc => MarkPainter.DrawTexts(dc, _textEdits.Where(t => t.Page == page), w, h)));
        }
        DrawAnnotations(s.Overlay, page);
        s.InkLayer = new MarksElement(dc => DrawInkLayer(dc, page));
        s.Overlay.Children.Add(s.InkLayer);
        foreach (var m in _matches)
            if (m.PageIndex == page) Add(s.Overlay, m.Rects, ReferenceEquals(m, _currentMatch) ? CurrentMatchBrush : MatchBrush);
        DrawCitation(s.Overlay, page);
        if (_selectionRects.TryGetValue(page, out var sel)) Add(s.Overlay, sel, SelectionBrush);
        else if (requestSelection && HasSelection && page >= Range().From.Page && page <= Range().To.Page)
            _ = UpdateSelectionRectsAsync();

        static void Add(Canvas overlay, IReadOnlyList<TextRect> rects, Brush brush)
        {
            foreach (var r in rects)
            {
                var box = new Rectangle { Width = r.Width, Height = r.Height, Fill = brush };
                Canvas.SetLeft(box, r.X);
                Canvas.SetTop(box, r.Y);
                overlay.Children.Add(box);
            }
        }
    }
}
