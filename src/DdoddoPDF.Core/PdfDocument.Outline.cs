using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

public sealed unsafe partial class PdfDocument
{
    private const int MaxOutlineDepth = 64;
    private const int MaxOutlineItems = 20000;

    /// <summary>목차(책갈피) 트리. 목차가 없으면 빈 목록.</summary>
    public Task<IReadOnlyList<OutlineNode>> GetOutlineAsync()
        => _queue.Run<IReadOnlyList<OutlineNode>>(() =>
        {
            if (_doc == 0) return [];
            var seen = new HashSet<nint>();   // 서로를 가리키는 잘못된 목차에서 멈추기 위해
            return ReadBookmarks(0, 0, seen);
        });

    private List<OutlineNode> ReadBookmarks(nint parent, int depth, HashSet<nint> seen)
    {
        var list = new List<OutlineNode>();
        if (depth >= MaxOutlineDepth) return list;
        for (nint b = PdfiumNative.FPDFBookmark_GetFirstChild(_doc, parent);
             b != 0 && seen.Count < MaxOutlineItems && seen.Add(b);
             b = PdfiumNative.FPDFBookmark_GetNextSibling(_doc, b))
        {
            list.Add(new OutlineNode
            {
                Title = ReadTitle(b),
                PageIndex = ReadPageIndex(b),
                IsExpanded = PdfiumNative.FPDFBookmark_GetCount(b) > 0,
                Children = ReadBookmarks(b, depth + 1, seen),
            });
        }
        return list;
    }

    private static string ReadTitle(nint bookmark)
    {
        // 길이는 끝의 0 문자를 포함한 바이트 수, 글자는 UTF-16LE
        uint bytes = (uint)PdfiumNative.FPDFBookmark_GetTitle(bookmark, null, new System.Runtime.InteropServices.CULong(0u)).Value;
        if (bytes < 2 || bytes > 8192) return "(제목 없음)";
        var buffer = new char[bytes / 2];
        fixed (char* p = buffer)
            PdfiumNative.FPDFBookmark_GetTitle(bookmark, p, new System.Runtime.InteropServices.CULong(bytes));
        string title = new string(buffer).TrimEnd('\0').ReplaceLineEndings(" ").Trim();
        return title.Length > 0 ? title : "(제목 없음)";
    }

    private int ReadPageIndex(nint bookmark)
    {
        nint dest = PdfiumNative.FPDFBookmark_GetDest(_doc, bookmark);
        if (dest == 0)
        {
            nint action = PdfiumNative.FPDFBookmark_GetAction(bookmark);
            if (action != 0 && PdfiumNative.FPDFAction_GetType(action).Value == PdfiumNative.ActionGoTo)
                dest = PdfiumNative.FPDFAction_GetDest(_doc, action);
        }
        if (dest == 0) return -1;
        int page = PdfiumNative.FPDFDest_GetDestPageIndex(_doc, dest);
        return page >= 0 && page < PageCount ? page : -1;
    }
}
