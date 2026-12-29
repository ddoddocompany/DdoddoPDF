using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>형광펜·메모: 고른 글자에 색을 칠하고, 메모를 붙이고, 우클릭 메뉴로 고치거나 지운다. 원본 PDF 는 바뀌지 않는다.</summary>
public sealed partial class PagesView
{
    private static readonly Brush YellowBrush = Frozen(Color.FromArgb(0x70, 0xFF, 0xEB, 0x3B));
    private static readonly Brush GreenBrush = Frozen(Color.FromArgb(0x70, 0x5C, 0xD6, 0x5C));
    private static readonly Brush PinkBrush = Frozen(Color.FromArgb(0x70, 0xFF, 0x6F, 0xB5));
    private static readonly Brush MemoMarkBrush = Frozen(Color.FromArgb(0xB0, 0x40, 0x40, 0x40));

    private List<PdfAnnotation> _annotations = [];
    private HighlightColor _lastColor = HighlightColor.Yellow;
    private ToolTip? _memoTip;
    private PdfAnnotation? _tipFor;

    public IReadOnlyList<PdfAnnotation> Annotations => _annotations;

    private static Brush BrushOf(HighlightColor c) => c switch { HighlightColor.Green => GreenBrush, HighlightColor.Pink => PinkBrush, _ => YellowBrush };

    private void InitAnnotations()
    {
        _canvas.ContextMenuOpening += OnCanvasContextMenuOpening;
        _canvas.MouseLeave += (_, _) => HideMemoTip();
    }

    /// <summary>글자 형광펜 목록만 바꿔 끼운다.</summary>
    public void SetAnnotations(IEnumerable<PdfAnnotation> list)
    {
        HideMemoTip();
        _annotations = list.ToList();
        DrawOverlays();
    }

    // ---------- 추가 ----------

    /// <summary>고른 글자에 형광펜을 칠한다. 고른 글자가 없으면 false.</summary>
    public async Task<bool> AddHighlightAsync(HighlightColor color, string? memo = null)
    {
        var doc = _doc;
        if (doc == null || !HasSelection) return false;
        var (from, to) = Range();
        var created = new List<PdfAnnotation>();
        try
        {
            for (int p = from.Page; p <= to.Page; p++)
            {
                var (start, count) = RangeOnPage(p, from, to);
                var rects = await doc.GetTextRectsAsync(p, start, count == int.MaxValue ? -1 : count);
                if (_doc != doc) return false;
                var (w, h) = doc.PageSizes[p];
                if (w <= 0 || h <= 0) continue;
                var norm = rects.Where(r => r.Width > 0 && r.Height > 0).Select(r => NormRect.FromPoints(r, w, h)).ToList();
                if (norm.Count == 0) continue;
                // 메모는 처음 쪽 형광펜에만 붙인다.
                created.Add(PdfAnnotation.Create(p, color, created.Count == 0 ? memo : null, norm));
            }
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException) { return false; }
        if (created.Count == 0) return false;
        _lastColor = color;
        ClearSelection();
        Commit(Marks with { Annotations = [.. _annotations, .. created] });
        return true;
    }

    /// <summary>마지막에 쓴 색(처음에는 노랑)으로 바로 칠한다. Ctrl+H.</summary>
    public Task<bool> HighlightSelectionAsync() => AddHighlightAsync(_lastColor);

    /// <summary>색과 메모를 고르는 창을 띄운 뒤 칠한다.</summary>
    public async Task AddHighlightWithMemoAsync()
    {
        if (!HasSelection) return;
        var dlg = new MemoDialog(_lastColor, "") { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        await AddHighlightAsync(dlg.Color, dlg.Memo);
    }

    // ---------- 찾기·그리기 ----------

    private PdfAnnotation? AnnotationAt(Point onCanvas)
    {
        if (_annotations.Count == 0 || _doc == null) return null;
        if (!TryLocate(onCanvas, nearest: false, out int page, out var pt)) return null;
        var (w, h) = _doc.PageSizes[page];
        if (w <= 0 || h <= 0) return null;
        double nx = pt.X / w, ny = pt.Y / h;
        for (int i = _annotations.Count - 1; i >= 0; i--)   // 나중에 칠한 것이 위
            if (_annotations[i].Page == page && _annotations[i].Hit(nx, ny)) return _annotations[i];
        return null;
    }

    private void DrawAnnotations(Canvas overlay, int page)
    {
        if (_annotations.Count == 0 || _doc == null || page >= _doc.PageSizes.Count) return;
        var (w, h) = _doc.PageSizes[page];
        foreach (var a in _annotations)
        {
            if (a.Page != page) continue;
            var brush = BrushOf(a.Color);
            foreach (var n in a.Rects)
            {
                var r = n.ToPoints(w, h);
                AddBox(overlay, r.X, r.Y, r.Width, r.Height, brush);
            }
            // 메모가 있는 형광펜은 마지막 줄 밑에 가는 줄을 그어 구분한다.
            if (a.Memo.Length > 0 && a.Rects.Count > 0)
            {
                var last = a.Rects[^1].ToPoints(w, h);
                AddBox(overlay, last.X, last.Bottom - 1.2, last.Width, 1.2, MemoMarkBrush);
            }
        }
    }

    private static void AddBox(Canvas overlay, double x, double y, double width, double height, Brush fill)
    {
        var box = new Rectangle { Width = Math.Max(0, width), Height = Math.Max(0, height), Fill = fill };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        overlay.Children.Add(box);
    }

    // ---------- 메모 말풍선 ----------

    private void UpdateMemoTip(Point onCanvas)
    {
        var hit = AnnotationAt(onCanvas);
        if (hit == null || hit.Memo.Length == 0) { HideMemoTip(); return; }
        if (ReferenceEquals(hit, _tipFor) && _memoTip is { IsOpen: true }) return;
        _memoTip ??= new ToolTip { Placement = PlacementMode.Mouse, StaysOpen = true, MaxWidth = 360 };
        _memoTip.PlacementTarget = this;
        _memoTip.Content = new TextBlock { Text = hit.Memo, TextWrapping = TextWrapping.Wrap };
        _memoTip.IsOpen = true;
        _tipFor = hit;
    }

    private void HideMemoTip()
    {
        _tipFor = null;
        if (_memoTip is { IsOpen: true }) _memoTip.IsOpen = false;
    }

    // ---------- 우클릭 메뉴 ----------

    private void OnCanvasContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        HideMemoTip();
        if (IsRegionCapturing) { CancelRegionCapture(); e.Handled = true; return; }   // 오른쪽 버튼 = 캡처 취소
        var hit = AnnotationAt(Mouse.GetPosition(_canvas));
        var menu = new ContextMenu();
        if (TextEditAt(Mouse.GetPosition(_canvas)) is { } text)
        {
            var change = new MenuItem { Header = text.Kind == TextEditKind.Replace ? "고친 문구 다시 고치기…" : "덧쓴 글 고치기…" };
            change.Click += (_, _) => EditTextEdit(text);
            var remove = new MenuItem { Header = text.Kind == TextEditKind.Replace ? "문구 고침 없애기" : "덧쓴 글 지우기" };
            remove.Click += (_, _) => DeleteTextEdit(text);
            menu.Items.Add(change);
            menu.Items.Add(remove);
        }
        if (hit != null)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var edit = new MenuItem { Header = "형광펜 메모 보기·고치기…" };
            edit.Click += (_, _) => EditAnnotation(hit);
            var delete = new MenuItem { Header = "형광펜 지우기" };
            delete.Click += (_, _) => DeleteAnnotation(hit);
            menu.Items.Add(edit);
            menu.Items.Add(delete);
        }
        if (HasSelection)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            AddColorItem(menu, "노랑 형광펜 (Ctrl+H)", HighlightColor.Yellow);
            AddColorItem(menu, "초록 형광펜", HighlightColor.Green);
            AddColorItem(menu, "분홍 형광펜", HighlightColor.Pink);
            var withMemo = new MenuItem { Header = "메모를 달아 형광펜 칠하기…" };
            withMemo.Click += async (_, _) => await AddHighlightWithMemoAsync();
            menu.Items.Add(withMemo);
        }
        if (menu.Items.Count == 0) { e.Handled = true; return; }   // 메뉴에 넣을 것이 없으면 열지 않는다
        _canvas.ContextMenu = menu;
    }

    private void AddColorItem(ContextMenu menu, string header, HighlightColor color)
    {
        var item = new MenuItem { Header = header };
        item.Click += async (_, _) => await AddHighlightAsync(color);
        menu.Items.Add(item);
    }

    private void EditAnnotation(PdfAnnotation a)
    {
        var dlg = new MemoDialog(a.Color, a.Memo) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        int i = _annotations.IndexOf(a);
        if (i < 0) return;
        var list = _annotations.ToList();
        list[i] = a with { Color = dlg.Color, Memo = dlg.Memo };
        _lastColor = dlg.Color;
        Commit(Marks with { Annotations = list });
    }

    private void DeleteAnnotation(PdfAnnotation a)
    {
        if (_annotations.Contains(a)) Commit(Marks with { Annotations = _annotations.Where(x => !ReferenceEquals(x, a)).ToList() });
    }
}
