using System.Runtime.InteropServices;
using System.Text;
using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

public sealed unsafe partial class PdfDocument
{
    private const int MaxLinksPerPage = 5000;
    private const uint MaxUriBytes = 4096;

    /// <summary>한 쪽의 링크(문서 안 쪽 이동, 웹 주소). 이동할 곳이 없는 링크는 뺀다.</summary>
    public Task<IReadOnlyList<PageLink>> GetPageLinksAsync(int index)
        => _queue.Run<IReadOnlyList<PageLink>>(() =>
        {
            if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
            nint page = PdfiumNative.FPDF_LoadPage(_doc, index);
            if (page == 0) throw new PdfException($"{index + 1}쪽을 읽을 수 없습니다.");
            try
            {
                var list = new List<PageLink>();
                int pos = 0;
                nint link;
                while (list.Count < MaxLinksPerPage && PdfiumNative.FPDFLink_Enumerate(page, &pos, &link) != 0)
                {
                    PdfiumNative.RectF r = default;
                    if (PdfiumNative.FPDFLink_GetAnnotRect(link, &r) == 0) continue;
                    var (target, uri) = ReadLinkTarget(link);
                    if (target < 0 && uri == null) continue;
                    list.Add(new PageLink(ToViewRect(index, page, r.Left, r.Top, r.Right, r.Bottom), target, uri));
                }
                return list;
            }
            finally { PdfiumNative.FPDF_ClosePage(page); }
        });

    private (int Page, string? Uri) ReadLinkTarget(nint link)
    {
        nint dest = PdfiumNative.FPDFLink_GetDest(_doc, link);
        if (dest == 0)
        {
            nint action = PdfiumNative.FPDFLink_GetAction(link);
            if (action == 0) return (-1, null);
            uint type = (uint)PdfiumNative.FPDFAction_GetType(action).Value;
            if (type == PdfiumNative.ActionUri) return (-1, ReadUri(action));
            if (type != PdfiumNative.ActionGoTo) return (-1, null);
            dest = PdfiumNative.FPDFAction_GetDest(_doc, action);
        }
        if (dest == 0) return (-1, null);
        int p = PdfiumNative.FPDFDest_GetDestPageIndex(_doc, dest);
        return (p >= 0 && p < PageCount ? p : -1, null);
    }

    private string? ReadUri(nint action)
    {
        // 길이는 끝의 0 을 포함한 바이트 수, 내용은 7비트 글자
        uint bytes = (uint)PdfiumNative.FPDFAction_GetURIPath(_doc, action, null, new CULong(0u)).Value;
        if (bytes < 2 || bytes > MaxUriBytes) return null;
        var buffer = new byte[bytes];
        fixed (byte* b = buffer) PdfiumNative.FPDFAction_GetURIPath(_doc, action, b, new CULong(bytes));
        string s = Encoding.ASCII.GetString(buffer).TrimEnd('\0').Trim();
        return s.Length > 0 ? s : null;
    }
}
