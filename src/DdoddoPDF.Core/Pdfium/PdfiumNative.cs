using System.Runtime.InteropServices;

namespace DdoddoPDF.Core.Pdfium;

/// <summary>pdfium.dll 함수 선언. 모든 호출은 렌더 스레드 하나에서만 한다.</summary>
internal static unsafe partial class PdfiumNative
{
    private const string Lib = "pdfium";

    [StructLayout(LayoutKind.Sequential)]
    public struct FileAccess
    {
        public nuint FileLen;
        public delegate* unmanaged[Cdecl]<void*, nuint, byte*, nuint, int> GetBlock;
        public void* Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    public const int FPDF_ANNOT = 0x01;
    public const int FPDF_LCD_TEXT = 0x02;
    public const int FPDF_PRINTING = 0x800;
    public const uint ErrPassword = 4;

    [LibraryImport(Lib)] public static partial void FPDF_InitLibrary();
    [LibraryImport(Lib)] public static partial void FPDF_DestroyLibrary();
    [LibraryImport(Lib)] public static partial uint FPDF_GetLastError();
    [LibraryImport(Lib)] public static partial nint FPDF_LoadCustomDocument(FileAccess* access, byte* password);
    [LibraryImport(Lib)] public static partial void FPDF_CloseDocument(nint doc);
    [LibraryImport(Lib)] public static partial int FPDF_GetPageCount(nint doc);
    [LibraryImport(Lib)] public static partial int FPDF_GetPageSizeByIndexF(nint doc, int index, SizeF* size);
    [LibraryImport(Lib)] public static partial nint FPDF_LoadPage(nint doc, int index);
    [LibraryImport(Lib)] public static partial void FPDF_ClosePage(nint page);
    [LibraryImport(Lib)] public static partial nint FPDFBitmap_Create(int width, int height, int alpha);
    [LibraryImport(Lib)] public static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport(Lib)] public static partial void FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);
    [LibraryImport(Lib)] public static partial byte* FPDFBitmap_GetBuffer(nint bitmap);
    [LibraryImport(Lib)] public static partial int FPDFBitmap_GetStride(nint bitmap);
    [LibraryImport(Lib)] public static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    public const uint ActionGoTo = 1;

    public const uint FindMatchCase = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float Left, Top, Right, Bottom;
    }

    // 문서 정보. tag 는 0으로 끝나는 ASCII, 결과는 UTF-16LE 이고 길이는 끝의 0 문자를 포함한 바이트 수.
    [LibraryImport(Lib)] public static partial CULong FPDF_GetMetaText(nint doc, byte* tag, void* buffer, CULong bufferBytes);
    [LibraryImport(Lib)] public static partial int FPDF_GetFileVersion(nint doc, int* fileVersion);

    // 편집 저장. 화면 좌표를 PDF 좌표로, 암호화 여부(-1 이면 없음).
    [LibraryImport(Lib)] public static partial int FPDF_DeviceToPage(nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int deviceX, int deviceY, double* pageX, double* pageY);
    [LibraryImport(Lib)] public static partial int FPDF_GetSecurityHandlerRevision(nint doc);

    // 글자
    [LibraryImport(Lib)] public static partial nint FPDFText_LoadPage(nint page);
    [LibraryImport(Lib)] public static partial void FPDFText_ClosePage(nint textPage);
    [LibraryImport(Lib)] public static partial int FPDFText_CountChars(nint textPage);
    [LibraryImport(Lib)] public static partial uint FPDFText_GetUnicode(nint textPage, int index);
    [LibraryImport(Lib)] public static partial int FPDFText_GetText(nint textPage, int start, int count, char* result);
    [LibraryImport(Lib)] public static partial int FPDFText_GetLooseCharBox(nint textPage, int index, RectF* rect);
    [LibraryImport(Lib)] public static partial int FPDFText_CountRects(nint textPage, int start, int count);
    [LibraryImport(Lib)] public static partial int FPDFText_GetRect(nint textPage, int rectIndex, double* left, double* top, double* right, double* bottom);
    [LibraryImport(Lib)] public static partial nint FPDFText_FindStart(nint textPage, char* findWhat, CULong flags, int startIndex);
    [LibraryImport(Lib)] public static partial int FPDFText_FindNext(nint find);
    [LibraryImport(Lib)] public static partial void FPDFText_FindClose(nint find);
    [LibraryImport(Lib)] public static partial int FPDFText_GetSchResultIndex(nint find);
    [LibraryImport(Lib)] public static partial int FPDFText_GetSchCount(nint find);
    [LibraryImport(Lib)] public static partial int FPDF_PageToDevice(nint page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, int* deviceX, int* deviceY);

    // 목차
    [LibraryImport(Lib)] public static partial nint FPDFBookmark_GetFirstChild(nint doc, nint bookmark);
    [LibraryImport(Lib)] public static partial nint FPDFBookmark_GetNextSibling(nint doc, nint bookmark);
    [LibraryImport(Lib)] public static partial CULong FPDFBookmark_GetTitle(nint bookmark, char* buffer, CULong bufferBytes);
    [LibraryImport(Lib)] public static partial int FPDFBookmark_GetCount(nint bookmark);
    [LibraryImport(Lib)] public static partial nint FPDFBookmark_GetDest(nint doc, nint bookmark);
    [LibraryImport(Lib)] public static partial nint FPDFBookmark_GetAction(nint bookmark);
    [LibraryImport(Lib)] public static partial CULong FPDFAction_GetType(nint action);
    [LibraryImport(Lib)] public static partial nint FPDFAction_GetDest(nint doc, nint action);
    [LibraryImport(Lib)] public static partial int FPDFDest_GetDestPageIndex(nint doc, nint dest);

    // 링크
    public const uint ActionUri = 3;
    [LibraryImport(Lib)] public static partial int FPDFLink_Enumerate(nint page, int* startPos, nint* linkAnnot);
    [LibraryImport(Lib)] public static partial int FPDFLink_GetAnnotRect(nint linkAnnot, RectF* rect);
    [LibraryImport(Lib)] public static partial nint FPDFLink_GetLinkAtPoint(nint page, double x, double y);
    [LibraryImport(Lib)] public static partial nint FPDFLink_GetDest(nint doc, nint link);
    [LibraryImport(Lib)] public static partial nint FPDFLink_GetAction(nint link);
    [LibraryImport(Lib)] public static partial CULong FPDFAction_GetURIPath(nint doc, nint action, byte* buffer, CULong bufferBytes);
}
