using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

public sealed unsafe partial class PdfDocument
{
    private const int DeviceScale = 100;   // 좌표를 바꿀 때 포인트당 눈금

    /// <summary>한 쪽의 글자 위치.</summary>
    public Task<PageText> GetPageTextAsync(int index)
        => _queue.Run(() => WithTextPage(index, (page, text) =>
        {
            int n = Math.Max(0, PdfiumNative.FPDFText_CountChars(text));
            var boxes = new TextRect[n];
            for (int i = 0; i < n; i++)
            {
                PdfiumNative.RectF r = default;
                if (PdfiumNative.FPDFText_GetLooseCharBox(text, i, &r) != 0)
                    boxes[i] = ToViewRect(index, page, r.Left, r.Top, r.Right, r.Bottom);
            }
            return new PageText(boxes);
        }));

    /// <summary>글자 범위를 덮는 네모들(줄 단위로 묶인다). count 가 -1 이면 쪽 끝까지.</summary>
    public Task<IReadOnlyList<TextRect>> GetTextRectsAsync(int index, int start, int count)
        => _queue.Run(() => WithTextPage(index, (page, text) => ReadRects(index, page, text, start, count)));

    /// <summary>글자 범위의 내용. count 가 int.MaxValue 면 쪽 끝까지.</summary>
    public Task<string> GetTextAsync(int index, int start, int count)
        => _queue.Run(() => WithTextPage(index, (_, text) =>
        {
            int total = Math.Max(0, PdfiumNative.FPDFText_CountChars(text));
            int from = Math.Clamp(start, 0, total);
            int n = Math.Min(count, total - from);
            if (n <= 0) return "";
            var buffer = new char[n * 2 + 1];   // 보조 평면 글자는 두 칸
            int written;
            fixed (char* p = buffer) written = PdfiumNative.FPDFText_GetText(text, from, n, p);
            return new string(buffer, 0, Math.Clamp(written, 0, buffer.Length)).TrimEnd('\0');
        }));

    /// <summary>한 쪽의 글자 전체. 낮은 우선순위라 많은 쪽을 읽는 동안에도 화면 그리기가 밀리지 않는다.</summary>
    public Task<string> GetPlainTextAsync(int index)
        => _queue.Run(() => WithTextPage(index, (_, text) =>
        {
            int total = Math.Max(0, PdfiumNative.FPDFText_CountChars(text));
            if (total == 0) return "";
            var buffer = new char[total * 2 + 1];
            int written;
            fixed (char* p = buffer) written = PdfiumNative.FPDFText_GetText(text, 0, total, p);
            return new string(buffer, 0, Math.Clamp(written, 0, buffer.Length)).TrimEnd('\0');
        }), lowPriority: true);

    /// <summary>글자 번호 순서의 유니코드 값. 찾은 위치를 글자 번호로 되돌릴 때 쓴다.</summary>
    public Task<IReadOnlyList<int>> GetPageCodePointsAsync(int index)
        => _queue.Run(() => WithTextPage<IReadOnlyList<int>>(index, (_, text) =>
        {
            var codes = new int[Math.Max(0, PdfiumNative.FPDFText_CountChars(text))];
            for (int i = 0; i < codes.Length; i++) codes[i] = (int)Math.Min(int.MaxValue, PdfiumNative.FPDFText_GetUnicode(text, i));
            return codes;
        }));

    /// <summary>한 쪽에서 찾는다. lowPriority 면 화면을 그리는 일이 없을 때만 실행한다(문서 전체 찾기).</summary>
    public Task<IReadOnlyList<SearchMatch>> FindOnPageAsync(int index, string query, bool matchCase, bool lowPriority = false)
        => _queue.Run(() => WithTextPage<IReadOnlyList<SearchMatch>>(index, (page, text) =>
        {
            var list = new List<SearchMatch>();
            if (string.IsNullOrEmpty(query)) return list;
            var flags = new System.Runtime.InteropServices.CULong(matchCase ? PdfiumNative.FindMatchCase : 0u);
            nint find;
            fixed (char* q = query)   // .NET 문자열은 끝에 0 이 붙은 UTF-16
                find = PdfiumNative.FPDFText_FindStart(text, q, flags, 0);
            if (find == 0) return list;
            try
            {
                while (PdfiumNative.FPDFText_FindNext(find) != 0)
                {
                    int start = PdfiumNative.FPDFText_GetSchResultIndex(find);
                    int count = PdfiumNative.FPDFText_GetSchCount(find);
                    list.Add(new SearchMatch(index, start, count, ReadRects(index, page, text, start, count)));
                }
            }
            finally { PdfiumNative.FPDFText_FindClose(find); }
            return list;
        }), lowPriority);

    // ---------- 렌더 스레드에서만 ----------

    private T WithTextPage<T>(int index, Func<nint, nint, T> work)
    {
        if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
        nint page = PdfiumNative.FPDF_LoadPage(_doc, index);
        if (page == 0) throw new PdfException($"{index + 1}쪽을 읽을 수 없습니다.");
        nint text = 0;
        try
        {
            text = PdfiumNative.FPDFText_LoadPage(page);
            if (text == 0) throw new PdfException($"{index + 1}쪽의 글자를 읽을 수 없습니다.");
            return work(page, text);
        }
        finally
        {
            if (text != 0) PdfiumNative.FPDFText_ClosePage(text);
            PdfiumNative.FPDF_ClosePage(page);
        }
    }

    private IReadOnlyList<TextRect> ReadRects(int index, nint page, nint text, int start, int count)
    {
        int n = PdfiumNative.FPDFText_CountRects(text, start, count);
        var list = new List<TextRect>(Math.Max(0, n));
        for (int i = 0; i < n; i++)
        {
            double left, top, right, bottom;
            if (PdfiumNative.FPDFText_GetRect(text, i, &left, &top, &right, &bottom) != 0)
                list.Add(ToViewRect(index, page, left, top, right, bottom));
        }
        ExpandToLineHeight(index, page, text, start, count, list);
        return list;
    }

    // GetRect 는 글자 모양에 딱 맞춘 네모라 높이가 들쭉날쭉하고, 모양이 없는 글꼴에서는 높이가 0 에 가깝다.
    // 강조 표시는 줄 높이(느슨한 글자 네모)까지 넓힌다.
    private void ExpandToLineHeight(int index, nint page, nint text, int start, int count, List<TextRect> rects)
    {
        int total = Math.Max(0, PdfiumNative.FPDFText_CountChars(text));
        int end = count < 0 ? total : (int)Math.Min(total, (long)start + count);
        for (int i = Math.Max(0, start); i < end; i++)
        {
            PdfiumNative.RectF r = default;
            if (PdfiumNative.FPDFText_GetLooseCharBox(text, i, &r) == 0) continue;
            var box = ToViewRect(index, page, r.Left, r.Top, r.Right, r.Bottom);
            if (box.Width <= 0 || box.Height <= 0) continue;
            double cx = box.X + box.Width / 2;
            for (int k = 0; k < rects.Count; k++)
            {
                var line = rects[k];
                if (cx < line.X || cx > line.Right || line.Y > box.Bottom + 0.5 || line.Bottom < box.Y - 0.5) continue;
                double top = Math.Min(line.Y, box.Y), bottom = Math.Max(line.Bottom, box.Bottom);
                rects[k] = line with { Y = top, Height = bottom - top };
                break;
            }
        }
    }

    // PDF 좌표(원점 왼쪽 아래, 회전·잘라내기 전)를 보이는 쪽의 왼쪽 위 기준으로 바꾼다.
    private TextRect ToViewRect(int index, nint page, double left, double top, double right, double bottom)
    {
        var (w, h) = PageSizes[index];
        int dw = (int)Math.Round(w * DeviceScale), dh = (int)Math.Round(h * DeviceScale);
        int x1, y1, x2, y2;
        PdfiumNative.FPDF_PageToDevice(page, 0, 0, dw, dh, 0, left, top, &x1, &y1);
        PdfiumNative.FPDF_PageToDevice(page, 0, 0, dw, dh, 0, right, bottom, &x2, &y2);
        return new TextRect(Math.Min(x1, x2) / (double)DeviceScale, Math.Min(y1, y2) / (double)DeviceScale,
            Math.Abs(x2 - x1) / (double)DeviceScale, Math.Abs(y2 - y1) / (double)DeviceScale);
    }
}
