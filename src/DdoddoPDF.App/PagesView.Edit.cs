using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

public enum EditTool { None, Pen, Highlighter, Eraser, ReplaceText, AddText }

/// <summary>손글씨(펜·형광펜·지우개), 문구 고치기, 글 덧쓰기, 실행 취소. 원본 PDF 는 바뀌지 않는다.</summary>
public sealed partial class PagesView
{
    private const double PointsPerPixel = 0.75;     // 100% 확대에서 1px = 0.75pt. 굵기는 px 로 고르고 pt 로 적는다
    private const double EraserRadius = 6;          // 지우개가 닿는 반지름(화면 DIP)
    public const int MinInkWidth = 1, MaxInkWidth = 16;

    private EditTool _tool;
    private EditHistory<PageMarks> _history = new();
    private List<InkStroke> _ink = [];
    private List<TextOverlayEdit> _textEdits = [];

    private int _strokePage = -1;                   // 그리는 중인 획의 쪽
    private readonly List<NormPoint> _strokePoints = [];
    private InkKind _strokeKind;
    private Point _strokeLast;                      // 마지막으로 담은 점(캔버스)
    private PageMarks? _beforeErase;                // 지우개를 끄는 동안의 처음 상태
    private bool _editingText;

    public EditTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            EndDrag();
            if (value != EditTool.None) { CancelRegionCapture(); ClearSelection(); HideMemoTip(); }
            _tool = value;
            _canvas.Cursor = ToolCursor();
            ToolChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ToolChanged;

    public string PenColor { get; set; } = MarkStyle.Black;
    public string HighlighterColor { get; set; } = MarkStyle.Yellow;
    public int PenWidth { get; set; } = 3;          // px
    public int HighlighterWidth { get; set; } = 14;

    /// <summary>덧붙인 것 전부. 저장·그림 저장·인쇄에 쓴다.</summary>
    public PageMarks Marks => new(_annotations.ToArray(), _ink.ToArray(), _textEdits.ToArray());

    /// <summary>덧붙인 것이 바뀌었다(실행 취소 포함). 저장은 받는 쪽에서 한다.</summary>
    public event EventHandler? MarksChanged;

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>지금 문서의 것으로 바꿔 끼운다(탭을 바꿀 때, 문서를 열 때). history 는 탭마다 따로 든다.</summary>
    public void SetMarks(PageMarks marks, EditHistory<PageMarks>? history = null)
    {
        CancelStroke();
        HideMemoTip();
        _history = history ?? new EditHistory<PageMarks>();
        Apply(marks);
    }

    private void Apply(PageMarks marks)
    {
        _annotations = marks.Annotations.ToList();
        _ink = marks.Ink.ToList();
        _textEdits = marks.Texts.ToList();
        DrawOverlays();
    }

    /// <summary>바꾸기 전 상태를 적고 바꾼다.</summary>
    private void Commit(PageMarks next)
    {
        _history.Push(Marks);
        Apply(next);
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        EndDrag();
        if (_history.Undo(Marks) is not { } previous) return;
        Apply(previous);
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        EndDrag();
        if (_history.Redo(Marks) is not { } next) return;
        Apply(next);
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------- 마우스·펜 ----------

    private Cursor? ToolCursor() => _tool switch
    {
        EditTool.Pen or EditTool.Highlighter => Cursors.Pen,
        EditTool.Eraser => Cursors.Cross,
        EditTool.ReplaceText => Cursors.Cross,
        EditTool.AddText => Cursors.IBeam,
        _ => null,
    };

    /// <summary>편집 도구를 고른 채 왼쪽 버튼(펜 끝·손가락)을 눌렀을 때.</summary>
    private void OnToolDown(MouseButtonEventArgs e)
    {
        var at = e.GetPosition(_canvas);
        bool inverted = e.StylusDevice?.Inverted == true;       // 펜의 지우개 쪽
        var tool = inverted && _tool is EditTool.Pen or EditTool.Highlighter ? EditTool.Eraser : _tool;
        switch (tool)
        {
            case EditTool.Pen or EditTool.Highlighter:
                if (!BeginStroke(at, tool == EditTool.Highlighter ? InkKind.Highlighter : InkKind.Pen)) return;
                StartDrag(Drag.Ink, e);
                break;
            case EditTool.Eraser:
                StartDrag(Drag.Erase, e);
                BeginErase();
                EraseAt(at);
                break;
            case EditTool.ReplaceText:
                _regionStart = at;
                StartDrag(Drag.TextBox, e);
                break;
            case EditTool.AddText:
                _ = AddTextAtAsync(at);
                break;
        }
    }

    /// <summary>캔버스 위의 점을 그 쪽의 비율 좌표로. 쪽 밖은 가장자리로 당긴다.</summary>
    private NormPoint ToNorm(int page, Point onCanvas)
    {
        double k = 96.0 / 72.0 * _zoom;
        var (w, h) = _doc!.PageSizes[page];
        var (x, y) = PageRotation.ToPage(_rotation, w, h, (onCanvas.X - PageLeft(page)) / k, (onCanvas.Y - _tops[page]) / k);
        return new NormPoint(Math.Clamp(x / w, 0, 1), Math.Clamp(y / h, 0, 1));
    }

    // ---------- 획 ----------

    internal bool BeginStroke(Point onCanvas, InkKind kind)
    {
        CancelStroke();
        if (!TryLocate(onCanvas, nearest: false, out int page, out _)) return false;
        _strokePage = page;
        _strokeKind = kind;
        _strokeLast = onCanvas;
        _strokePoints.Add(ToNorm(page, onCanvas));
        InvalidateStroke();
        return true;
    }

    internal void ContinueStroke(Point onCanvas)
    {
        if (_strokePage < 0 || (onCanvas - _strokeLast).Length < 0.7) return;
        _strokeLast = onCanvas;
        _strokePoints.Add(ToNorm(_strokePage, onCanvas));
        InvalidateStroke();
    }

    internal void EndStroke()
    {
        if (_strokePage < 0) return;
        var (color, width) = StrokeStyle();
        var stroke = InkStroke.Create(_strokePage, _strokeKind, color, width, _strokePoints);
        CancelStroke();
        Commit(Marks with { Ink = [.. _ink, stroke] });
    }

    private void CancelStroke()
    {
        if (_strokePage < 0) return;
        int page = _strokePage;
        _strokePage = -1;
        _strokePoints.Clear();
        if (_slots.TryGetValue(page, out var s)) s.InkLayer?.InvalidateVisual();
    }

    private (string Color, double Width) StrokeStyle()
        => _strokeKind == InkKind.Highlighter
            ? (HighlighterColor, Math.Clamp(HighlighterWidth, MinInkWidth, MaxInkWidth) * PointsPerPixel)
            : (PenColor, Math.Clamp(PenWidth, MinInkWidth, MaxInkWidth) * PointsPerPixel);

    private void InvalidateStroke()
    {
        if (_slots.TryGetValue(_strokePage, out var s)) s.InkLayer?.InvalidateVisual();
    }

    private void DrawInkLayer(DrawingContext dc, int page)
    {
        if (_doc == null || page >= _doc.PageSizes.Count) return;
        var (w, h) = _doc.PageSizes[page];
        MarkPainter.DrawInk(dc, _ink.Where(s => s.Page == page), w, h);
        if (page != _strokePage) return;
        var (color, width) = StrokeStyle();
        MarkPainter.DrawStroke(dc, color, width, _strokeKind == InkKind.Highlighter ? MarkStyle.HighlighterOpacity : 1,
            _strokePoints, w, h);
    }

    // ---------- 지우개 ----------

    internal void BeginErase() => _beforeErase = Marks;

    /// <summary>그 자리에 닿은 획을 지운다.</summary>
    internal void EraseAt(Point onCanvas)
    {
        if (!TryLocate(onCanvas, nearest: false, out int page, out var pt)) return;
        var (w, h) = _doc!.PageSizes[page];
        double tolerance = EraserRadius / (96.0 / 72.0 * _zoom);
        if (_ink.RemoveAll(s => s.Page == page && s.Hit(pt.X, pt.Y, w, h, tolerance)) > 0 && _slots.TryGetValue(page, out var slot))
            slot.InkLayer?.InvalidateVisual();
    }

    /// <summary>끌기 한 번에 지운 것은 실행 취소 한 번으로 되살아난다.</summary>
    internal void EndErase()
    {
        if (_beforeErase is not { } before) return;
        _beforeErase = null;
        if (before.Ink.Count == _ink.Count) return;
        _history.Push(before);
        MarksChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------- 문구 고치기·덧쓰기 ----------

    private TextOverlayEdit? TextEditAt(Point onCanvas)
    {
        if (_textEdits.Count == 0 || !TryLocate(onCanvas, nearest: false, out int page, out var pt)) return null;
        var (w, h) = _doc!.PageSizes[page];
        return _textEdits.LastOrDefault(t => t.Page == page && t.Box.Contains(pt.X / w, pt.Y / h));
    }

    /// <summary>글 덧쓰기: 누른 자리에 새 글. 이미 쓴 글을 누르면 고친다.</summary>
    private async Task AddTextAtAsync(Point onCanvas)
    {
        if (TextEditAt(onCanvas) is { } existing) { EditTextEdit(existing); return; }
        var doc = _doc;
        if (doc == null || !TryLocate(onCanvas, nearest: false, out int page, out var pt)) return;
        await System.Windows.Threading.Dispatcher.Yield();                    // 누른 동작을 끝낸 뒤에 창을 띄운다
        if (_doc != doc || _editingText) return;

        var (w, h) = doc.PageSizes[page];
        var dlg = new TextEditDialog(TextEditKind.Add, "", _lastTextSize, _lastTextColor, null, null) { Owner = Window.GetWindow(this) };
        if (!ShowTextDialog(dlg) || _doc != doc || string.IsNullOrWhiteSpace(dlg.EditedText)) return;
        AddText(page, new Point(pt.X / w, pt.Y / h), dlg.EditedText, dlg.TextSize, dlg.TextColor);
    }

    /// <summary>비율 좌표 at 에 글 상자를 놓는다. 오른쪽·아래로 넘치면 안으로 당긴다.</summary>
    internal void AddText(int page, Point at, string text, double fontSize, string color)
    {
        var (w, h) = _doc!.PageSizes[page];
        var box = FitBox(at, MarkPainter.MeasureText(text, fontSize), w, h);
        _lastTextSize = fontSize;
        _lastTextColor = color;
        Commit(Marks with { Texts = [.. _textEdits, TextOverlayEdit.Create(page, TextEditKind.Add, box, text, fontSize, color, null)] });
    }

    private static NormRect FitBox(Point at, Size size, double pageWidth, double pageHeight)
    {
        double w = Math.Min(1, size.Width / pageWidth), h = Math.Min(1, size.Height / pageHeight);
        return new NormRect(Math.Clamp(at.X, 0, 1 - w), Math.Clamp(at.Y, 0, 1 - h), w, h);
    }

    private double _lastTextSize = 12;
    private string _lastTextColor = MarkStyle.Black;

    private bool ShowTextDialog(TextEditDialog dlg)
    {
        _editingText = true;
        try { return dlg.ShowDialog() == true; }
        finally { _editingText = false; }
    }

    /// <summary>문구 고치기: 끌어서 고른 네모를 덮고 새 글을 넣는다.</summary>
    private async Task ReplaceTextInAsync(Point from, Point to)
    {
        var doc = _doc;
        if (doc == null) return;
        if (!TryLocate(from, nearest: false, out int page, out _)) return;
        if (Math.Abs(to.X - from.X) < MinRegionSide || Math.Abs(to.Y - from.Y) < MinRegionSide)
        {
            if (TextEditAt(from) is { } existing) EditTextEdit(existing);
            return;
        }
        var a = ToNorm(page, from);
        var b = ToNorm(page, to);
        var box = new NormRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        ReplaceSuggestion suggestion;
        try { suggestion = await SuggestReplaceAsync(doc, page, box); }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException) { return; }
        if (_doc != doc || _editingText) return;

        var dlg = new TextEditDialog(TextEditKind.Replace, suggestion.Text, suggestion.FontSize, _lastTextColor, suggestion.Background, suggestion.Background)
        { Owner = Window.GetWindow(this) };
        if (!ShowTextDialog(dlg) || _doc != doc) return;
        ReplaceText(page, suggestion.Box, dlg.EditedText, dlg.TextSize, dlg.TextColor, dlg.BackgroundColor ?? MarkStyle.White);
    }

    internal void ReplaceText(int page, NormRect box, string text, double fontSize, string color, string background)
    {
        _lastTextColor = color;
        Commit(Marks with { Texts = [.. _textEdits, TextOverlayEdit.Create(page, TextEditKind.Replace, box, text, fontSize, color, background)] });
    }

    internal sealed record ReplaceSuggestion(NormRect Box, string Text, double FontSize, string Background);

    /// <summary>고른 네모에서 원래 글·글자 크기·바탕색을 알아낸다. 네모는 걸친 글자를 다 덮도록 넓힌다.</summary>
    internal async Task<ReplaceSuggestion> SuggestReplaceAsync(PdfDocument doc, int page, NormRect box)
    {
        var (w, h) = doc.PageSizes[page];
        var picked = box.ToPoints(w, h);
        var chars = (await doc.GetPageTextAsync(page)).Boxes;
        var inside = new List<int>();
        for (int i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            if (c.Width > 0 && c.Height > 0 && box.Contains((c.X + c.Width / 2) / w, (c.Y + c.Height / 2) / h)) inside.Add(i);
        }

        var text = new StringBuilder();
        for (int k = 0; k < inside.Count;)
        {
            int end = k;
            while (end + 1 < inside.Count && inside[end + 1] == inside[end] + 1) end++;
            if (text.Length > 0) text.Append('\n');
            text.Append((await doc.GetTextAsync(page, inside[k], end - k + 1)).Trim('\r', '\n'));
            k = end + 1;
        }

        double fontSize;
        if (inside.Count > 0)
        {
            var heights = inside.Select(i => chars[i].Height).Order().ToList();
            fontSize = Math.Round(heights[heights.Count / 2] / 1.2 * 2) / 2;
            double left = Math.Min(picked.X, inside.Min(i => chars[i].X)), top = Math.Min(picked.Y, inside.Min(i => chars[i].Y));
            double right = Math.Max(picked.Right, inside.Max(i => chars[i].Right)), bottom = Math.Max(picked.Bottom, inside.Max(i => chars[i].Bottom));
            box = NormRect.FromPoints(new TextRect(left, top, right - left, bottom - top), w, h);
        }
        else fontSize = Math.Round(picked.Height / TextEditLayout.LineHeight * 2) / 2;

        return new ReplaceSuggestion(box, text.ToString().Replace("\r\n", "\n"),
            Math.Clamp(fontSize, TextOverlayEdit.MinFontSize, TextOverlayEdit.MaxFontSize), await DominantColorAsync(doc, page, box));
    }

    /// <summary>네모 안에서 가장 많은 색(대개 바탕색).</summary>
    private static async Task<string> DominantColorAsync(PdfDocument doc, int page, NormRect box)
    {
        var (w, h) = doc.PageSizes[page];
        double scale = Math.Min(2, 2000 / Math.Max(w, h));
        int fullW = Math.Max(1, (int)(w * scale)), fullH = Math.Max(1, (int)(h * scale));
        int x = Math.Clamp((int)(box.X * fullW), 0, fullW - 1), y = Math.Clamp((int)(box.Y * fullH), 0, fullH - 1);
        int cw = Math.Clamp((int)(box.Width * fullW), 1, fullW - x), ch = Math.Clamp((int)(box.Height * fullH), 1, fullH - y);
        using var bmp = await doc.RenderRegionAsync(page, fullW, fullH, x, y, cw, ch);
        var counts = new Dictionary<int, int>();
        for (int row = 0; row < ch; row++)
            for (int col = 0; col < cw; col++)
            {
                int o = row * bmp.Stride + col * 4;
                int key = bmp.Pixels[o + 2] << 16 | bmp.Pixels[o + 1] << 8 | bmp.Pixels[o];
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        int best = counts.MaxBy(kv => kv.Value).Key;
        return MarkStyle.ToHex((byte)(best >> 16), (byte)(best >> 8), (byte)best);
    }

    private void EditTextEdit(TextOverlayEdit edit)
    {
        if (_editingText || _doc == null) return;
        var dlg = new TextEditDialog(edit.Kind, edit.Text, edit.FontSize, edit.Color, edit.Background, null) { Owner = Window.GetWindow(this) };
        var doc = _doc;
        if (!ShowTextDialog(dlg) || _doc != doc) return;
        UpdateTextEdit(edit, dlg.EditedText, dlg.TextSize, dlg.TextColor, dlg.BackgroundColor);
    }

    internal void UpdateTextEdit(TextOverlayEdit edit, string text, double fontSize, string color, string? background)
    {
        int i = _textEdits.IndexOf(edit);
        if (i < 0) return;
        if (edit.Kind == TextEditKind.Add && string.IsNullOrWhiteSpace(text)) { DeleteTextEdit(edit); return; }
        var box = edit.Box;
        if (edit.Kind == TextEditKind.Add)
        {
            var (w, h) = _doc!.PageSizes[edit.Page];
            box = FitBox(new Point(box.X, box.Y), MarkPainter.MeasureText(text, fontSize), w, h);
        }
        var list = _textEdits.ToList();
        list[i] = edit with { Box = box, Text = text, FontSize = fontSize, Color = color, Background = background };
        Commit(Marks with { Texts = list });
    }

    private void DeleteTextEdit(TextOverlayEdit edit)
    {
        if (_textEdits.Contains(edit)) Commit(Marks with { Texts = _textEdits.Where(t => !ReferenceEquals(t, edit)).ToList() });
    }
}
