using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>
/// 손글씨·문구 편집·글자 형광펜을 그린다. 좌표는 회전 전 쪽의 포인트(왼쪽 위 기준)이고, 확대·회전은 부르는 쪽이 변환으로 맞춘다.
/// 화면, 그림 저장, 인쇄, 발표가 모두 이 코드를 쓴다. PDF 저장(<see cref="PdfEditExporter"/>)도 같은 배치 규칙을 따른다.
/// </summary>
internal static class MarkPainter
{
    private static readonly Typeface Malgun = new("Malgun Gothic");

    public static Color ColorOf(string hex, double opacity = 1)
    {
        MarkStyle.TryParseColor(hex, out var c);
        return Color.FromArgb((byte)Math.Round(opacity * 255), c.R, c.G, c.B);
    }

    private static Brush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static FormattedText Line(string text, double fontSize, Brush brush)
        => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Malgun, fontSize, brush, 1.0);

    /// <summary>글 상자에 필요한 크기(포인트).</summary>
    public static Size MeasureText(string text, double fontSize)
    {
        var lines = TextEditLayout.Lines(text);
        double width = lines.Max(l => Line(l, fontSize, Brushes.Black).WidthIncludingTrailingWhitespace);
        return new Size(Math.Max(fontSize, width), lines.Length * TextEditLayout.LineHeight * fontSize);
    }

    public static void DrawTexts(DrawingContext dc, IEnumerable<TextOverlayEdit> texts, double pageWidth, double pageHeight)
    {
        foreach (var t in texts)
        {
            double x = t.Box.X * pageWidth, y = t.Box.Y * pageHeight;
            if (t.Kind == TextEditKind.Replace)
                dc.DrawRectangle(Solid(ColorOf(t.Background ?? MarkStyle.White)), null,
                    new Rect(x, y, t.Box.Width * pageWidth, t.Box.Height * pageHeight));
            var brush = Solid(ColorOf(t.Color));
            var lines = TextEditLayout.Lines(t.Text);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var line = Line(lines[i], t.FontSize, brush);
                double baseline = y + (TextEditLayout.Baseline + i * TextEditLayout.LineHeight) * t.FontSize;
                dc.DrawText(line, new Point(x, baseline - line.Baseline));
            }
        }
    }

    public static void DrawHighlights(DrawingContext dc, IEnumerable<PdfAnnotation> annotations, double pageWidth, double pageHeight)
    {
        foreach (var a in annotations)
        {
            var (r, g, b) = MarkStyle.TextHighlightRgb(a.Color);
            var brush = Solid(Color.FromArgb(MarkStyle.TextHighlightAlpha, r, g, b));
            foreach (var n in a.Rects)
                dc.DrawRectangle(brush, null, new Rect(n.X * pageWidth, n.Y * pageHeight, n.Width * pageWidth, n.Height * pageHeight));
        }
    }

    public static void DrawInk(DrawingContext dc, IEnumerable<InkStroke> strokes, double pageWidth, double pageHeight)
    {
        foreach (var s in strokes) DrawStroke(dc, s.Color, s.Width, s.Opacity, s.Points, pageWidth, pageHeight);
    }

    public static void DrawStroke(DrawingContext dc, string color, double width, double opacity,
        IReadOnlyList<NormPoint> points, double pageWidth, double pageHeight)
    {
        if (points.Count == 0) return;
        var brush = Solid(ColorOf(color, opacity));
        var first = new Point(points[0].X * pageWidth, points[0].Y * pageHeight);
        if (points.Count == 1)
        {
            dc.DrawEllipse(brush, null, first, width / 2, width / 2);
            return;
        }
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(first, false, false);
            g.PolyLineTo(points.Skip(1).Select(p => new Point(p.X * pageWidth, p.Y * pageHeight)).ToList(), true, true);
        }
        geometry.Freeze();
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    /// <summary>한 쪽에 덧붙인 것을 아래부터(글, 형광펜, 손글씨) 모두 그린다.</summary>
    public static void DrawPage(DrawingContext dc, PageMarks marks, int page, double pageWidth, double pageHeight)
    {
        DrawTexts(dc, marks.Texts.Where(t => t.Page == page), pageWidth, pageHeight);
        DrawHighlights(dc, marks.Annotations.Where(a => a.Page == page), pageWidth, pageHeight);
        DrawInk(dc, marks.Ink.Where(s => s.Page == page), pageWidth, pageHeight);
    }

    public static bool HasMarks(PageMarks marks, int page)
        => marks.Texts.Any(t => t.Page == page) || marks.Annotations.Any(a => a.Page == page) || marks.Ink.Any(s => s.Page == page);
}

/// <summary>그리기 코드를 그대로 화면 요소로 올린다.</summary>
internal sealed class MarksElement(Action<DrawingContext> draw) : FrameworkElement
{
    protected override void OnRender(DrawingContext drawingContext) => draw(drawingContext);
}
