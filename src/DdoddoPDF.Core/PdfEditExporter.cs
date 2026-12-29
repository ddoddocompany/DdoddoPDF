using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace DdoddoPDF.Core;

/// <summary>편집 저장이 안 되는 까닭. Message 는 사용자에게 그대로 보인다.</summary>
public sealed class PdfExportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// 문구 고치기·글 덧쓰기·손글씨(·글자 형광펜)를 PDF 쪽에 그려 넣어 저장한다(PDFsharp). 원래 쪽 내용은 그대로 두고 위에 덧그린다.
/// 덮인 원래 글자는 파일 안에 남으므로 비밀을 지우는 용도가 아니다.
/// </summary>
public static class PdfEditExporter
{
    // PDFsharp 의 글꼴 설정은 프로세스에 하나라서 저장은 한 번에 하나만 한다.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// sourcePath 에 marks 를 그려 targetPath 로 저장한다. 먼저 같은 폴더의 임시 파일에 다 쓰고, 다시 열어 확인한 뒤 바꿔치기한다.
    /// </summary>
    /// <param name="beforeReplace">바꿔치기 직전에 부른다. 원본을 덮어쓸 때 열어 둔 문서를 닫는 데 쓴다.</param>
    public static async Task ExportAsync(RenderQueue queue, string sourcePath, string targetPath, PageMarks marks,
        bool includeHighlights = true, Func<Task>? beforeReplace = null)
    {
        string source = Path.GetFullPath(sourcePath), target = Path.GetFullPath(targetPath);
        string temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.ddoddo-tmp");
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            IReadOnlyList<(double Width, double Height)> sizes;
            var spaces = new Dictionary<int, PageSpace>();
            PdfDocument original;
            try { original = await PdfDocument.OpenAsync(queue, source).ConfigureAwait(false); }
            catch (PdfPasswordException ex) { throw new PdfExportException("암호가 걸린 PDF 는 편집 내용을 파일에 저장할 수 없어요.", ex); }
            using (original)
            {
                if (await original.IsEncryptedAsync().ConfigureAwait(false))
                    throw new PdfExportException("암호나 편집 제한이 걸린 PDF 는 편집 내용을 파일에 저장할 수 없어요.");
                sizes = original.PageSizes;
                foreach (int page in MarkedPages(marks, includeHighlights).Where(p => p < original.PageCount))
                    spaces[page] = await original.GetPageSpaceAsync(page).ConfigureAwait(false);
            }

            await Task.Run(() => Write(source, temp, marks, includeHighlights, sizes, spaces)).ConfigureAwait(false);
            await VerifyAsync(queue, temp, sizes.Count).ConfigureAwait(false);

            if (beforeReplace != null) await beforeReplace().ConfigureAwait(false);
            Replace(temp, target);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 남은 임시 파일은 해가 없다 */ }
            Gate.Release();
        }
    }

    private static IEnumerable<int> MarkedPages(PageMarks marks, bool includeHighlights)
        => marks.Ink.Select(s => s.Page)
            .Concat(marks.Texts.Select(t => t.Page))
            .Concat(includeHighlights ? marks.Annotations.Select(a => a.Page) : [])
            .Where(p => p >= 0)
            .Distinct();

    private static void Write(string source, string temp, PageMarks marks, bool includeHighlights,
        IReadOnlyList<(double Width, double Height)> sizes, Dictionary<int, PageSpace> spaces)
    {
        WindowsFonts.Register();
        try
        {
            using var input = new MemoryStream(File.ReadAllBytes(source));
            using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
            if (document.PageCount != sizes.Count) throw new PdfExportException("PDF 의 쪽 수를 다르게 읽어 저장을 멈췄어요.");
            foreach (var (index, space) in spaces.OrderBy(kv => kv.Key))
                DrawPage(document.Pages[index], index, sizes[index], space, marks, includeHighlights);
            document.Save(temp);
        }
        catch (Exception ex) when (ex is not (PdfExportException or IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            throw new PdfExportException($"이 PDF 는 편집 저장을 지원하지 않아요.\n{ex.Message}", ex);
        }
    }

    private static void DrawPage(PdfPage page, int index, (double Width, double Height) size, PageSpace space,
        PageMarks marks, bool includeHighlights)
    {
        // 쪽 회전과 잘라낸 영역은 PageSpace 가 알고 있으므로, PDFsharp 에는 돌리지 않은 쪽으로 보이게 한다.
        int rotate = page.Rotate;
        page.Rotate = 0;
        try
        {
            using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var (w, h) = size;

            // XGraphics(왼쪽 위 원점, 아래로 +) 는 PDF 좌표 (x, y) 를 (x, 쪽 높이 - y) 로 본다.
            double height = page.MediaBox.Height;
            g.MultiplyTransform(new XMatrix(
                space.AxisX.X, -space.AxisX.Y,
                space.AxisY.X, -space.AxisY.Y,
                space.Origin.X, height - space.Origin.Y));

            // 아래부터: 글 고치기·덧쓰기, 글자 형광펜, 손글씨. 화면에 그리는 순서와 같다.
            foreach (var t in marks.Texts)
                if (t.Page == index) DrawText(g, t, w, h);
            if (includeHighlights)
                foreach (var a in marks.Annotations)
                    if (a.Page == index) DrawHighlight(g, a, w, h);
            foreach (var s in marks.Ink)
                if (s.Page == index) DrawStroke(g, s, w, h);
        }
        finally { page.Rotate = rotate; }
    }

    private static XColor Color(string hex, double opacity = 1)
    {
        MarkStyle.TryParseColor(hex, out var c);
        return XColor.FromArgb((int)Math.Round(opacity * 255), c.R, c.G, c.B);
    }

    private static void DrawText(XGraphics g, TextOverlayEdit t, double w, double h)
    {
        double x = t.Box.X * w, y = t.Box.Y * h;
        if (t.Kind == TextEditKind.Replace)
            g.DrawRectangle(new XSolidBrush(Color(t.Background ?? MarkStyle.White)), x, y, t.Box.Width * w, t.Box.Height * h);
        if (string.IsNullOrWhiteSpace(t.Text)) return;
        var font = new XFont(WindowsFonts.Family, t.FontSize, XFontStyleEx.Regular,
            new XPdfFontOptions(PdfFontEncoding.Unicode));
        var brush = new XSolidBrush(Color(t.Color));
        var lines = TextEditLayout.Lines(t.Text);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            double baseline = y + (TextEditLayout.Baseline + i * TextEditLayout.LineHeight) * t.FontSize;
            g.DrawString(lines[i], font, brush, new XPoint(x, baseline), XStringFormats.BaseLineLeft);
        }
    }

    private static void DrawHighlight(XGraphics g, PdfAnnotation a, double w, double h)
    {
        var (r, gr, b) = MarkStyle.TextHighlightRgb(a.Color);
        var brush = new XSolidBrush(XColor.FromArgb(MarkStyle.TextHighlightAlpha, r, gr, b));
        foreach (var n in a.Rects)
            g.DrawRectangle(brush, n.X * w, n.Y * h, n.Width * w, n.Height * h);
    }

    private static void DrawStroke(XGraphics g, InkStroke s, double w, double h)
    {
        if (s.Points.Count == 0) return;
        var color = Color(s.Color, s.Opacity);
        var points = s.Points.Select(p => new XPoint(p.X * w, p.Y * h)).ToArray();
        if (points.Length == 1)
        {
            g.DrawEllipse(new XSolidBrush(color), points[0].X - s.Width / 2, points[0].Y - s.Width / 2, s.Width, s.Width);
            return;
        }
        var pen = new XPen(color, s.Width) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
        g.DrawLines(pen, points);
    }

    private static async Task VerifyAsync(RenderQueue queue, string path, int pageCount)
    {
        try
        {
            using var saved = await PdfDocument.OpenAsync(queue, path).ConfigureAwait(false);
            if (saved.PageCount != pageCount) throw new PdfExportException("저장한 파일의 쪽 수가 달라 저장을 멈췄어요.");
        }
        catch (PdfException ex) { throw new PdfExportException("저장한 파일을 다시 열 수 없어 저장을 멈췄어요.", ex); }
    }

    private static void Replace(string temp, string target)
    {
        if (!File.Exists(target)) { File.Move(temp, target); return; }
        try { File.Replace(temp, target, null); }
        catch (Exception ex) when (ex is PlatformNotSupportedException or IOException) { File.Move(temp, target, overwrite: true); }
    }

    /// <summary>윈도우의 맑은 고딕을 PDFsharp 에 알려 준다(저장한 PDF 에는 쓴 글자만 담긴다).</summary>
    private sealed class WindowsFonts : IFontResolver
    {
        public const string Family = "DdoddoMalgun";
        private static readonly object Lock = new();

        public static void Register()
        {
            lock (Lock)
            {
                if (GlobalFontSettings.FontResolver is not WindowsFonts) GlobalFontSettings.FontResolver = new WindowsFonts();
            }
        }

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
            => new(isBold ? "malgunbd.ttf" : "malgun.ttf");

        public byte[]? GetFont(string faceName)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), faceName);
            if (!File.Exists(path)) throw new PdfExportException("맑은 고딕 글꼴을 찾을 수 없어 글을 저장할 수 없어요.");
            return File.ReadAllBytes(path);
        }
    }
}
