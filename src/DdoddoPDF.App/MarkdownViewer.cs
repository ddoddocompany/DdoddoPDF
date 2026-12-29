using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>
/// 마크다운 문서를 보여 주는 화면. <see cref="FlowDocumentScrollViewer"/> 위에 <see cref="MarkdownDocument"/> 를 그린다.
/// 색은 앱 리소스(Ink, Muted, Line, Panel, Surface, Accent)를 참조해서 테마가 바뀌면 같이 바뀐다.
/// 글자 고르기와 Ctrl+C 복사는 뷰어 기본 동작을 쓴다.
/// </summary>
internal sealed class MarkdownViewer : FlowDocumentScrollViewer
{
    public const double MinZoomPercent = 25, MaxZoomPercent = 500;
    private const double BodySize = 15;
    private const long MaxImageBytes = 30L * 1024 * 1024;
    private static readonly FontFamily BodyFont = new("Segoe UI, Malgun Gothic");
    private static readonly FontFamily MonoFont = new("Consolas, D2Coding, Malgun Gothic");
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp"];

    // 찾은 곳 강조색은 테마마다 다르다(어두운 화면의 밝은 글자가 읽히게). UiThemePalette 의 MatchBg, CurrentMatchBg.
    private const int MaxHighlights = 2000;    // 너무 많이 일치하면 앞쪽부터 이만큼만 칠한다(개수 표시는 전체)
    private Brush MatchBrush => (Brush)FindResource("MatchBg");
    private Brush CurrentMatchBrush => (Brush)FindResource("CurrentMatchBg");

    private string _baseDir = "";
    private MarkdownDocument? _source;

    // 찾기: 문서 글자를 한 줄로 이어 붙인 것과, 각 조각의 시작 위치.
    private string? _flat;
    private readonly List<(int Start, int Length, TextPointer Pointer)> _segments = [];
    private readonly List<(int Start, int Length)> _matches = [];
    private readonly List<TextRange?> _ranges = [];     // _matches 와 같은 순서. 칠하지 않은 곳은 null
    private readonly List<(int Start, int Length)> _codeSpans = [];   // 인라인 코드 조각(_flat 기준). 강조를 걷을 때 바탕색을 되살리는 데 쓴다
    private readonly HashSet<int> _preparedSpans = [];  // 바탕을 값으로 바꿔 둔 인라인 코드 조각 번호(_codeSpans 기준)
    private readonly HashSet<int> _extraPainted = [];   // MaxHighlights 를 넘어서 칠해진 일치 번호
    private int _current = -1;                          // 주황으로 칠한 일치 번호
    private int _paintedCount;                          // _ranges 앞쪽에서 칠한 개수
    private bool _painted;                              // 문서에 강조색이 칠해져 있다
    private int _buildVersion;                          // 문서를 다시 만들 때마다 올라간다(늦게 끝난 그림 읽기를 버린다)
    private readonly SemaphoreSlim _imageGate = new(3); // 그림을 동시에 읽는 개수
    private static readonly object CodeTag = new();     // 인라인 코드 Run 표시

    /// <summary>눌린 웹 링크(http, https, mailto 만 올라온다). 열기 전 확인은 창에서 한다.</summary>
    public event Action<string>? LinkActivated;

    /// <summary>
    /// 눌린 상대 경로 마크다운 링크. 첫 값은 문서에 적힌 주소, 둘째 값은 안전 검사를 통과하고 실제 있는 파일의 전체 경로(아니면 null).
    /// </summary>
    public event Action<string, string?>? RelativeMarkdownActivated;
    public event EventHandler? ZoomChanged;

    public int MatchCount => _matches.Count;
    public double ZoomPercent => Zoom;

    public MarkdownViewer()
    {
        IsToolBarVisible = false;
        IsSelectionEnabled = true;
        IsInactiveSelectionHighlightEnabled = true;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        MinZoom = MinZoomPercent;
        MaxZoom = MaxZoomPercent;
        Zoom = 100;
        Focusable = true;
        BorderThickness = new Thickness(0);
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        // 기본 오른쪽 버튼 메뉴는 앱 색을 따르지 않아 직접 만든다.
        ContextMenu = new ContextMenu
        {
            Items =
            {
                new MenuItem { Header = "복사", InputGestureText = "Ctrl+C", Command = ApplicationCommands.Copy, CommandTarget = this },
                new MenuItem { Header = "모두 선택", InputGestureText = "Ctrl+A", Command = ApplicationCommands.SelectAll, CommandTarget = this },
            },
        };
    }

    // ---------- 확대 ----------

    public void SetZoomPercent(double percent)
    {
        double next = Math.Clamp(Math.Round(percent), MinZoomPercent, MaxZoomPercent);
        if (Math.Abs(next - Zoom) < 0.01) return;
        Zoom = next;
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SetZoomPercent(e.Delta > 0 ? Zoom * 1.1 : Zoom / 1.1);
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    // ---------- 그리기 ----------

    public void Load(MarkdownDocument md, string baseDirectory)
    {
        _baseDir = baseDirectory;
        _source = md;
        BuildDocument();
    }

    private void BuildDocument()
    {
        var md = _source ?? new MarkdownDocument([]);
        _buildVersion++;
        _flat = null;
        _matches.Clear();
        _ranges.Clear();
        _segments.Clear();
        _codeSpans.Clear();
        _extraPainted.Clear();
        _preparedSpans.Clear();
        _current = -1;
        _paintedCount = 0;
        _painted = false;

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(40, 28, 40, 56),
            FontFamily = BodyFont,
            FontSize = BodySize,
            TextAlignment = TextAlignment.Left,
            MaxPageWidth = 980,
            IsOptimalParagraphEnabled = false,
        };
        doc.SetResourceReference(TextElement.ForegroundProperty, "Ink");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Surface");

        foreach (var block in md.Blocks) doc.Blocks.Add(RenderBlock(block));
        if (doc.Blocks.Count == 0)
        {
            var empty = new Paragraph(new Run("내용이 없는 문서예요.")) { Margin = new Thickness(0) };
            empty.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            doc.Blocks.Add(empty);
        }
        Document = doc;
    }

    private Block RenderBlock(MdBlock block)
    {
        switch (block)
        {
            case MdHeading h:
            {
                double[] scale = [2.0, 1.6, 1.35, 1.15, 1.0, 1.0];
                int lv = Math.Clamp(h.Level, 1, 6);
                var p = new Paragraph
                {
                    FontSize = BodySize * scale[lv - 1],
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, lv <= 2 ? 22 : 16, 0, 10),
                };
                if (lv == 6) p.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                if (lv <= 2)
                {
                    p.BorderThickness = new Thickness(0, 0, 0, 1);
                    p.Padding = new Thickness(0, 0, 0, 6);
                    p.SetResourceReference(Block.BorderBrushProperty, "Line");
                }
                AddInlines(p.Inlines, h.Inlines);
                return p;
            }
            case MdParagraph para:
                return BodyParagraph(para.Inlines, null, new Thickness(0, 0, 0, 12));

            case MdQuote q:
            {
                var s = new Section
                {
                    BorderThickness = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(14, 2, 0, 2),
                    Margin = new Thickness(0, 0, 0, 12),
                };
                s.SetResourceReference(Block.BorderBrushProperty, "Line");
                s.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                foreach (var b in q.Blocks) s.Blocks.Add(RenderBlock(b));
                return s;
            }
            case MdCodeBlock c:
                return RenderCodeBlock(c);

            case MdRule:
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 10) };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                return new BlockUIContainer(line);
            }
            case MdList l:
                return RenderList(l);

            case MdTable t:
                return RenderTable(t);
        }
        return new Paragraph();
    }

    private Paragraph BodyParagraph(IReadOnlyList<MdInline> inlines, string? prefix, Thickness margin)
    {
        var p = new Paragraph { Margin = margin };
        if (prefix != null) p.Inlines.Add(new Run(prefix));
        AddInlines(p.Inlines, inlines);
        // 그림이 들어 있는 줄은 줄 높이를 고정하지 않는다(그림이 잘린다).
        if (!ContainsImage(inlines))
        {
            p.LineHeight = 24;
            p.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        return p;
    }

    private static bool ContainsImage(IEnumerable<MdInline> nodes) => nodes.Any(n => n switch
    {
        MdImage => true,
        MdStrong s => ContainsImage(s.Children),
        MdEmphasis e => ContainsImage(e.Children),
        MdStrike k => ContainsImage(k.Children),
        MdLink l => ContainsImage(l.Children),
        _ => false,
    });

    private static Block RenderCodeBlock(MdCodeBlock c)
    {
        var p = new Paragraph
        {
            FontFamily = MonoFont,
            FontSize = BodySize * 0.92,
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12),
            BorderThickness = new Thickness(1),
            TextAlignment = TextAlignment.Left,
        };
        p.SetResourceReference(TextElement.BackgroundProperty, "Panel");
        p.SetResourceReference(Block.BorderBrushProperty, "Line");
        var lines = c.Text.Replace("\t", "    ").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) p.Inlines.Add(new LineBreak());
            p.Inlines.Add(new Run(lines[i]));
        }
        return p;
    }

    private Block RenderList(MdList l)
    {
        bool allTasks = l.Items.Count > 0 && l.Items.All(i => i.Checked != null);
        var list = new List
        {
            MarkerStyle = allTasks ? TextMarkerStyle.None : l.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            StartIndex = l.Ordered ? Math.Max(1, l.Start) : 1,
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(allTasks ? 6 : 26, 0, 0, 0),
            MarkerOffset = 8,
        };
        foreach (var item in l.Items)
        {
            var li = new ListItem();
            bool first = true;
            foreach (var b in item.Blocks)
            {
                if (first && item.Checked != null && b is MdParagraph para)
                    li.Blocks.Add(BodyParagraph(para.Inlines, item.Checked == true ? "☑ " : "☐ ", new Thickness(0, 0, 0, 4)));
                else if (b is MdParagraph plain)
                    li.Blocks.Add(BodyParagraph(plain.Inlines, null, new Thickness(0, 0, 0, 4)));
                else
                {
                    if (first && item.Checked != null)
                        li.Blocks.Add(BodyParagraph([], item.Checked == true ? "☑ " : "☐ ", new Thickness(0, 0, 0, 4)));
                    li.Blocks.Add(RenderBlock(b));
                }
                first = false;
            }
            if (item.Blocks.Count == 0)
                li.Blocks.Add(BodyParagraph([], item.Checked == null ? null : item.Checked == true ? "☑ " : "☐ ", new Thickness(0, 0, 0, 4)));
            list.ListItems.Add(li);
        }
        return list;
    }

    private Block RenderTable(MdTable t)
    {
        int cols = Math.Max(1, t.Header.Count);
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 4, 0, 14),
            BorderThickness = new Thickness(1, 1, 0, 0),
        };
        table.SetResourceReference(Block.BorderBrushProperty, "Line");
        for (int i = 0; i < cols; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        TableRow MakeRow(IReadOnlyList<IReadOnlyList<MdInline>> cells, bool header)
        {
            var row = new TableRow();
            for (int c = 0; c < cols; c++)
            {
                var p = new Paragraph { Margin = new Thickness(0) };
                if (c < cells.Count) AddInlines(p.Inlines, cells[c]);
                var align = c < t.Aligns.Count ? t.Aligns[c] : MdAlign.None;
                p.TextAlignment = align switch { MdAlign.Center => TextAlignment.Center, MdAlign.Right => TextAlignment.Right, _ => TextAlignment.Left };
                var cell = new TableCell(p) { BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(10, 6, 10, 6) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "Line");
                if (header)
                {
                    cell.FontWeight = FontWeights.SemiBold;
                    cell.SetResourceReference(TableCell.BackgroundProperty, "Panel");
                }
                row.Cells.Add(cell);
            }
            return row;
        }

        group.Rows.Add(MakeRow(t.Header, true));
        foreach (var r in t.Rows) group.Rows.Add(MakeRow(r, false));
        return table;
    }

    // ---------- 글줄 안쪽 ----------

    private void AddInlines(InlineCollection target, IEnumerable<MdInline> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case MdText t:
                    target.Add(new Run(t.Text));
                    break;
                case MdCode c:
                {
                    var run = new Run(c.Text) { FontFamily = MonoFont, FontSize = BodySize * 0.92, Tag = CodeTag };
                    run.SetResourceReference(TextElement.BackgroundProperty, "Panel");
                    target.Add(run);
                    break;
                }
                case MdStrong s:
                {
                    var span = new Span { FontWeight = FontWeights.Bold };
                    AddInlines(span.Inlines, s.Children);
                    target.Add(span);
                    break;
                }
                case MdEmphasis e:
                {
                    var span = new Span { FontStyle = FontStyles.Italic };
                    AddInlines(span.Inlines, e.Children);
                    target.Add(span);
                    break;
                }
                case MdStrike k:
                {
                    var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                    AddInlines(span.Inlines, k.Children);
                    target.Add(span);
                    break;
                }
                case MdLink l when l.IsSafe:
                {
                    var link = new Hyperlink { ToolTip = l.Url };
                    link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    AddInlines(link.Inlines, l.Children);
                    string url = l.Url;
                    link.Click += (_, _) => LinkActivated?.Invoke(url);
                    target.Add(link);
                    break;
                }
                case MdLink l when MarkdownLinks.TryGetRelativeMarkdownPath(l.Url, out _):
                {
                    // 문서 폴더 기준 상대 경로의 마크다운 파일: 눌렀을 때 있는 파일이면 새 탭으로 연다.
                    var link = new Hyperlink { ToolTip = l.Url };
                    link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    AddInlines(link.Inlines, l.Children);
                    string url = l.Url;
                    link.Click += (_, _) =>
                        RelativeMarkdownActivated?.Invoke(url, MarkdownLinks.TryResolve(_baseDir, url, out string full) ? full : null);
                    target.Add(link);
                    break;
                }
                case MdLink l:
                {
                    // http, https, mailto 가 아닌 주소(file:, javascript: 등)는 눌러서 열 수 없다.
                    var span = new Span { ToolTip = $"안전을 위해 열지 않는 주소예요.\n{l.Url}" };
                    AddInlines(span.Inlines, l.Children);
                    target.Add(span);
                    break;
                }
                case MdImage im:
                    target.Add(RenderImage(im));
                    break;
                case MdLineBreak:
                    target.Add(new LineBreak());
                    break;
            }
        }
    }

    private Inline RenderImage(MdImage im)
    {
        // 경로 검사와 파일 확인만 지금 하고, 그림을 읽어 들이는 일은 뒤에서 한다(그림이 많은 문서도 바로 열린다).
        string? file = ResolveImageFile(im.Source);
        if (file != null)
        {
            var image = new Image
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                MaxWidth = 900,
                ToolTip = im.Alt.Length > 0 ? im.Alt : null,
            };
            var container = new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center };
            _ = LoadImageAsync(file, image, container, im.Alt, _buildVersion, DecodeWidthLimit());
            return container;
        }
        // 파일이 없거나 열 수 없으면 대체 글을 보여 준다.
        var alt = new Run(im.Alt.Length > 0 ? $"[{im.Alt}]" : "[그림]") { ToolTip = "그림을 불러오지 못했어요." };
        alt.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        return alt;
    }

    /// <summary>문서 폴더 기준 상대 경로 그림만 읽는다. 웹 주소·절대 경로·네트워크 경로는 읽지 않는다.</summary>
    private string? ResolveImageFile(string source)
    {
        try
        {
            string s = source.Trim();
            if (s.Length == 0) return null;
            try { s = Uri.UnescapeDataString(s); } catch (UriFormatException) { /* 그대로 쓴다 */ }
            int cut = s.IndexOfAny(['?', '#']);
            if (cut >= 0) s = s[..cut];
            s = s.Replace('/', '\\');
            if (s.Length == 0 || s.Contains(':') || Path.IsPathRooted(s) || s.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            if (!ImageExtensions.Contains(Path.GetExtension(s), StringComparer.OrdinalIgnoreCase)) return null;

            string full = Path.GetFullPath(Path.Combine(_baseDir, s));
            var info = new FileInfo(full);
            return !info.Exists || info.Length > MaxImageBytes ? null : full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>그림을 읽을 때 가로 픽셀 상한. 화면에 그려지는 너비(최대 900, 확대·화면 배율 반영)까지만 있으면 되고 더 크게 읽을 이유가 없다.</summary>
    internal int DecodeWidthLimit()
    {
        double viewWidth = ActualWidth > 0 ? ActualWidth : 1200;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double shown = Math.Min(900, viewWidth) * dpi * Math.Max(1, Zoom / 100);
        return (int)Math.Clamp(Math.Ceiling(shown), 900, 2400);
    }

    private async Task LoadImageAsync(string file, Image image, InlineUIContainer container, string alt, int version, int widthLimit)
    {
        BitmapSource? bmp;
        await _imageGate.WaitAsync();
        try
        {
            if (version != _buildVersion) return;
            try { bmp = await Task.Run(() => DecodeImage(file, widthLimit)); }
            catch (Exception) { bmp = null; }
        }
        finally { _imageGate.Release(); }
        if (version != _buildVersion) return;           // 그동안 문서가 다시 만들어졌다
        if (bmp != null) { image.Source = bmp; return; }
        // 읽지 못하면 같은 자리에 대체 글을 보여 준다(문서 구조는 그대로 두어 찾기 위치가 어긋나지 않는다).
        var text = new TextBlock { Text = alt.Length > 0 ? $"[{alt}]" : "[그림]", ToolTip = "그림을 불러오지 못했어요." };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        container.Child = text;
    }

    /// <summary>백그라운드에서 부른다. 아주 큰 그림은 widthLimit 로 줄여서 읽고, 읽지 못하면 null.</summary>
    private static BitmapSource? DecodeImage(string full, int widthLimit)
    {
        try
        {
            var frame = BitmapDecoder.Create(new Uri(full), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth;

            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;      // 파일을 잡고 있지 않는다
            bi.UriSource = new Uri(full);
            if (width > widthLimit) bi.DecodePixelWidth = widthLimit;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or InvalidOperationException or System.Runtime.InteropServices.COMException or UriFormatException)
        {
            return null;
        }
    }

    // ---------- 찾기 ----------

    /// <summary>글자를 한 줄로 이어 붙인 것과 조각 위치를 만든다. 문서를 다시 만들기 전까지는 한 번만 만들고 계속 쓴다.</summary>
    private void EnsureFlat()
    {
        if (_flat != null) return;
        _segments.Clear();
        _codeSpans.Clear();
        var sb = new StringBuilder();
        if (Document is { } doc)
        {
            var end = doc.ContentEnd;
            var ptr = doc.ContentStart;
            while (ptr != null && ptr.CompareTo(end) < 0)
            {
                switch (ptr.GetPointerContext(LogicalDirection.Forward))
                {
                    case TextPointerContext.Text:
                    {
                        string run = ptr.GetTextInRun(LogicalDirection.Forward);
                        _segments.Add((sb.Length, run.Length, ptr));
                        if (run.Length > 0 && ptr.Parent is Run { Tag: var tag } && ReferenceEquals(tag, CodeTag))
                            _codeSpans.Add((sb.Length, run.Length));
                        sb.Append(run);
                        break;
                    }
                    case TextPointerContext.ElementStart when ptr.GetAdjacentElement(LogicalDirection.Forward) is LineBreak:
                    case TextPointerContext.ElementEnd when ptr.GetAdjacentElement(LogicalDirection.Forward) is Paragraph or TableCell:
                    case TextPointerContext.EmbeddedElement:
                        if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                        break;
                }
                ptr = ptr.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        _flat = sb.ToString();
    }

    /// <summary>
    /// 글을 찾아 일치하는 곳을 센다. 일치하는 곳 전부를 노랗게 칠하고 찾은 개수를 돌려준다.
    /// 지금 고른 곳을 주황으로 바꾸고 화면에 보이게 하는 것은 <see cref="ShowMatch"/>.
    /// </summary>
    public int Find(string query, bool matchCase)
    {
        ClearFind();
        if (query.Length == 0 || Document == null) return 0;
        EnsureFlat();
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int at = 0;
        while (at <= _flat!.Length - query.Length)
        {
            int k = _flat.IndexOf(query, at, cmp);
            if (k < 0) break;
            _matches.Add((k, query.Length));
            at = k + query.Length;
            if (_matches.Count >= 20000) break;
        }

        // 칠하면 글 조각이 쪼개져 위치 계산이 달라지므로, 칠하기 전에 모든 범위를 먼저 잡아 둔다.
        foreach (var (start, length) in _matches)
        {
            var from = PointerAt(start, false);
            var to = PointerAt(start + length, true);
            _ranges.Add(from == null || to == null ? null : new TextRange(from, to));
        }
        PrepareCodeSpans(_matches.Take(MaxHighlights));
        PaintMatches();
        return _matches.Count;
    }

    private void PaintMatches()
    {
        // 화면에 붙어 있으면 칠할 때마다 다시 배치해서 몇 배 느리므로, 떼어 놓고 한꺼번에 칠한 뒤 다시 붙인다.
        var doc = Document;
        Document = null;
        try
        {
            for (int i = 0; i < _ranges.Count && i < MaxHighlights; i++)
            {
                _ranges[i]?.ApplyPropertyValue(TextElement.BackgroundProperty, MatchBrush);
                _painted = true;
                _paintedCount = i + 1;
            }
        }
        catch (InvalidOperationException) { /* 칠하지 못해도 찾기는 계속한다 */ }
        finally { Document = doc; }
    }

    /// <summary>
    /// 모든 강조를 걷어낸다. 문서를 다시 만들지 않고, 칠했던 곳(일치한 개수만큼)의 배경색만 원래대로 되돌린다.
    /// 인라인 코드의 바탕은 칠하면서 지워지므로 테마 색 연결로 다시 걸어 준다.
    /// </summary>
    public void ClearFind()
    {
        var ranges = _ranges.ToArray();
        int painted = _paintedCount;
        var extra = _extraPainted.ToArray();
        bool repaint = _painted;
        _matches.Clear();
        _ranges.Clear();
        _extraPainted.Clear();
        _current = -1;
        _paintedCount = 0;
        _painted = false;
        if (!repaint || Document is not { } doc) return;

        // 많이 칠했을 때는 화면에서 떼어 놓고 걷어야 빠르다. 떼면 위치가 처음으로 돌아가므로 보던 위치를 기억해 둔다.
        bool detach = painted + extra.Length > 40;
        double offset = detach ? ContentScroller?.VerticalOffset ?? 0 : 0;
        if (detach) Document = null;
        try
        {
            var cleared = new List<int>(painted + extra.Length);
            for (int i = 0; i < painted && i < ranges.Length; i++) cleared.Add(i);
            cleared.AddRange(extra.Where(i => i < ranges.Length));
            foreach (int i in cleared)
                if (ranges[i] is { } range) ClearBackground(range);
            RestoreCodeBackgrounds();
        }
        catch (InvalidOperationException) { /* 걷지 못해도 찾기는 계속한다 */ }
        finally
        {
            if (detach)
            {
                Document = doc;
                if (offset > 0 && ContentScroller is { } sv)
                {
                    UpdateLayout();
                    sv.ScrollToVerticalOffset(offset);
                }
            }
        }
    }

    /// <summary>
    /// 범위 안 글 조각들의 배경색을 칠하기 전 상태(값 없음)로 되돌린다.
    /// TextRange.ApplyPropertyValue 는 UnsetValue 를 받지 않아서 조각(Run)마다 직접 ClearValue 한다.
    /// </summary>
    private static void ClearBackground(TextRange range)
    {
        var end = range.End;
        for (var p = range.Start; p != null && p.CompareTo(end) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text && p.Parent is TextElement element
                && element.ReadLocalValue(TextElement.BackgroundProperty) is Brush)   // 칠한 값만 지운다(테마 색 연결은 그대로)
                element.ClearValue(TextElement.BackgroundProperty);
    }

    // 인라인 코드 조각(Run)의 바탕은 테마 색 연결(리소스 참조)이다. 칠하면 Run 이 쪼개지는데, 쪼개며 복사된 연결 위에
    // 다시 칠하거나 바꾸면 WPF 가 NullReferenceException 을 낸다. 그래서 칠하기 전에 그 조각의 바탕을 지금 색 값으로 바꿔 두고
    // (값은 복사·덮어쓰기가 안전하다), 강조를 걷을 때 조각마다 새 연결을 걸어 원래대로 되돌린다.

    /// <summary>matches 와 겹치는 인라인 코드 조각의 번호들(_codeSpans 는 시작 위치 순서).</summary>
    private SortedSet<int> OverlappingCodeSpans(IEnumerable<(int Start, int Length)> matches)
    {
        var spans = new SortedSet<int>();
        if (_codeSpans.Count == 0) return spans;
        foreach (var (start, length) in matches)
        {
            int end = start + length;
            int lo = 0, hi = _codeSpans.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_codeSpans[mid].Start + _codeSpans[mid].Length <= start) lo = mid + 1; else hi = mid;
            }
            for (int k = lo; k < _codeSpans.Count && _codeSpans[k].Start < end; k++)
                if (_codeSpans[k].Start + _codeSpans[k].Length > start) spans.Add(k);
        }
        return spans;
    }

    private IEnumerable<Run> RunsOfCodeSpan(int k)
    {
        var (start, length) = _codeSpans[k];
        if (PointerAt(start, false) is not { } from || PointerAt(start + length, true) is not { } to) yield break;
        for (var p = from; p != null && p.CompareTo(to) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text && p.Parent is Run run) yield return run;
    }

    private void PrepareCodeSpans(IEnumerable<(int Start, int Length)> matches)
    {
        var panel = TryFindResource("Panel") as Brush;
        foreach (int k in OverlappingCodeSpans(matches))
        {
            if (!_preparedSpans.Add(k)) continue;
            foreach (var run in RunsOfCodeSpan(k).ToList())
            {
                if (run.ReadLocalValue(TextElement.BackgroundProperty) is not System.Windows.Expression) continue;
                if (panel != null) run.Background = panel; else run.ClearValue(TextElement.BackgroundProperty);
            }
        }
    }

    /// <summary>값으로 바꿔 둔 인라인 코드 조각에 테마 색 연결을 다시 건다.</summary>
    private void RestoreCodeBackgrounds()
    {
        foreach (int k in _preparedSpans)
            foreach (var run in RunsOfCodeSpan(k).ToList())
                if (run.ReadLocalValue(TextElement.BackgroundProperty) is not System.Windows.Expression)
                    run.SetResourceReference(TextElement.BackgroundProperty, "Panel");
        _preparedSpans.Clear();
    }

    private ScrollViewer? ContentScroller => Template?.FindName("PART_ContentHost", this) as ScrollViewer;

    private TextPointer? PointerAt(int index, bool isEnd)
    {
        // 끝 위치는 마지막 글자가 든 조각 기준으로 잡는다.
        int target = isEnd ? index - 1 : index;
        int lo = 0, hi = _segments.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            var seg = _segments[mid];
            if (target < seg.Start) hi = mid - 1;
            else if (target >= seg.Start + seg.Length) lo = mid + 1;
            else return AdvanceText(seg.Pointer, index - seg.Start);
        }
        return null;
    }

    /// <summary>
    /// start 에서 글자 chars 개만큼 앞으로 간 위치. 칠하면 글 조각(Run)이 쪼개져 요소 경계가 끼므로,
    /// 경계를 세지 않고 글자만 센다(그래서 한 번 칠한 뒤에도 같은 조각 정보를 계속 쓸 수 있다).
    /// </summary>
    private static TextPointer? AdvanceText(TextPointer start, int chars)
    {
        var p = start;
        while (p != null)
        {
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                int len = p.GetTextRunLength(LogicalDirection.Forward);
                if (chars <= len) return p.GetPositionAtOffset(chars);
                chars -= len;
                p = p.GetPositionAtOffset(len);
            }
            else p = p.GetNextContextPosition(LogicalDirection.Forward);
            if (p == null) break;
        }
        return null;
    }

    /// <summary>index 번째(0부터) 결과를 진한 주황으로 바꾸고 화면에 보이게 한다. 이전에 고른 곳은 노랑으로 돌아간다.</summary>
    public void ShowMatch(int index)
    {
        if (index < 0 || index >= _ranges.Count || Document == null) return;
        try
        {
            if (_current >= 0 && _current < _ranges.Count && _current != index)
                _ranges[_current]?.ApplyPropertyValue(TextElement.BackgroundProperty, MatchBrush);
            _current = index;
            if (_ranges[index] is not { } range) return;
            if (index >= MaxHighlights) PrepareCodeSpans([_matches[index]]);   // 처음 칠하는 곳이 인라인 코드면 바탕을 먼저 값으로 바꿔 둔다
            range.ApplyPropertyValue(TextElement.BackgroundProperty, CurrentMatchBrush);
            _painted = true;
            if (index >= MaxHighlights) _extraPainted.Add(index);
            ScrollTo(range.Start);
        }
        catch (InvalidOperationException) { /* 색을 못 바꿔도 찾기는 계속한다 */ }
    }

    private void ScrollTo(TextPointer pos)
    {
        try
        {
            var rect = pos.GetCharacterRect(LogicalDirection.Forward);
            if (Template?.FindName("PART_ContentHost", this) is ScrollViewer sv && !rect.IsEmpty)
            {
                double top = rect.Top * Zoom / 100, bottom = rect.Bottom * Zoom / 100;
                if (top < sv.VerticalOffset || bottom > sv.VerticalOffset + sv.ViewportHeight)
                    sv.ScrollToVerticalOffset(Math.Max(0, top - sv.ViewportHeight / 3));
                return;
            }
        }
        catch (InvalidOperationException) { /* 아래에서 대신 보이게 한다 */ }
        (pos.Parent as FrameworkContentElement)?.BringIntoView();
    }
}
