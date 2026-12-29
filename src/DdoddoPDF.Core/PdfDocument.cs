using System.Runtime.InteropServices;
using System.Text;
using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

/// <summary>PDF 문서 하나. 모든 PDFium 접근은 RenderQueue 스레드에서 한다.</summary>
public sealed unsafe partial class PdfDocument : IDisposable
{
    private readonly RenderQueue _queue;
    private nint _doc;
    private FileStream? _stream;
    private GCHandle _streamHandle;
    private PdfiumNative.FileAccess* _access;

    public int PageCount { get; private set; }

    /// <summary>쪽 크기(포인트, 1/72 인치). 인덱스는 0부터.</summary>
    public IReadOnlyList<(double Width, double Height)> PageSizes { get; private set; } = [];

    private PdfDocument(RenderQueue queue) => _queue = queue;

    public static Task<PdfDocument> OpenAsync(RenderQueue queue, string path, string? password = null)
    {
        var d = new PdfDocument(queue);
        return queue.Run(() => { d.OpenCore(path, password); return d; });
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int GetBlock(void* param, nuint position, byte* buffer, nuint size)
    {
        try
        {
            var stream = (FileStream)GCHandle.FromIntPtr((nint)param).Target!;
            stream.Position = (long)position;
            var span = new Span<byte>(buffer, (int)size);
            int total = 0;
            while (total < span.Length)
            {
                int n = stream.Read(span[total..]);
                if (n <= 0) return 0;
                total += n;
            }
            return 1;
        }
        catch { return 0; }
    }

    private void OpenCore(string path, string? password)
    {
        // 한글·긴 경로 문제를 피하려고 직접 연 스트림을 넘긴다. 다른 프로그램과 공유 읽기.
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        _streamHandle = GCHandle.Alloc(_stream);
        _access = (PdfiumNative.FileAccess*)NativeMemory.Alloc((nuint)sizeof(PdfiumNative.FileAccess));
        _access->FileLen = (nuint)_stream.Length;
        _access->GetBlock = &GetBlock;
        _access->Param = (void*)GCHandle.ToIntPtr(_streamHandle);

        byte[]? pw = password is null ? null : Encoding.UTF8.GetBytes(password + "\0");
        fixed (byte* pwPtr = pw)
            _doc = PdfiumNative.FPDF_LoadCustomDocument(_access, pwPtr);

        if (_doc == 0)
        {
            uint err = PdfiumNative.FPDF_GetLastError();
            ReleaseNative();
            throw err == PdfiumNative.ErrPassword
                ? new PdfPasswordException("암호가 필요하거나 맞지 않습니다.")
                : new PdfException($"문서를 열 수 없습니다. (오류 {err})");
        }

        PageCount = PdfiumNative.FPDF_GetPageCount(_doc);
        var sizes = new List<(double, double)>(PageCount);
        for (int i = 0; i < PageCount; i++)
        {
            PdfiumNative.SizeF s = default;
            sizes.Add(PdfiumNative.FPDF_GetPageSizeByIndexF(_doc, i, &s) != 0 ? (s.Width, s.Height) : (612, 792));
        }
        PageSizes = sizes;
    }

    /// <summary>한 쪽을 지정한 픽셀 크기로 그린다.</summary>
    public Task<PdfBitmap> RenderPageAsync(int index, int pixelWidth, int pixelHeight)
        => RenderPageAsync(index, pixelWidth, pixelHeight, null).ContinueWith(t => t.Result!, TaskContinuationOptions.ExecuteSynchronously);

    /// <summary>한 쪽을 그린다. 차례가 왔을 때 stillWanted 가 false 면 그리지 않고 null 을 돌려준다(빠른 스크롤 때 밀린 요청 버리기).</summary>
    public Task<PdfBitmap?> RenderPageAsync(int index, int pixelWidth, int pixelHeight, Func<bool>? stillWanted, bool lowPriority = false, int rotation = 0)
        => _queue.Run<PdfBitmap?>(() =>
        {
            if (stillWanted != null && !stillWanted()) return null;
            return Render(index, pixelWidth, pixelHeight, PdfiumNative.FPDF_ANNOT | PdfiumNative.FPDF_LCD_TEXT, rotation);
        }, lowPriority);

    /// <summary>
    /// 그림 파일·클립보드용으로 한 쪽의 일부를 그린다(화면용 LCD 글자 다듬기는 끈다).
    /// pageWidth·pageHeight 는 쪽 전체를 그릴 때의 픽셀 크기(회전한 뒤), x·y·width·height 는 그 안에서 잘라 낼 부분.
    /// 잘라 낼 크기만큼만 메모리를 쓴다.
    /// </summary>
    public Task<PdfBitmap> RenderRegionAsync(int index, int pageWidth, int pageHeight, int x, int y, int width, int height, int rotation = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return _queue.Run(() => Render(index, width, height, PdfiumNative.FPDF_ANNOT, rotation, -x, -y, pageWidth, pageHeight));
    }

    // 렌더 스레드에서만 부른다. rotation: 보기 회전(시계 방향 90도 단위). pixelWidth·pixelHeight 는 비트맵 크기.
    // sizeX·sizeY 를 주면 그 크기로 그린 쪽을 (startX, startY) 만큼 옮겨 비트맵에 걸친 부분만 남긴다.
    private PdfBitmap Render(int index, int pixelWidth, int pixelHeight, int flags, int rotation = 0,
        int startX = 0, int startY = 0, int sizeX = 0, int sizeY = 0)
    {
        if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
        nint page = PdfiumNative.FPDF_LoadPage(_doc, index);
        if (page == 0) throw new PdfException($"{index + 1}쪽을 읽을 수 없습니다.");
        nint bmp = PdfiumNative.FPDFBitmap_Create(pixelWidth, pixelHeight, 0);
        try
        {
            PdfiumNative.FPDFBitmap_FillRect(bmp, 0, 0, pixelWidth, pixelHeight, 0xFFFFFFFF);
            PdfiumNative.FPDF_RenderPageBitmap(bmp, page, startX, startY, sizeX > 0 ? sizeX : pixelWidth, sizeY > 0 ? sizeY : pixelHeight,
                PageRotation.Normalize(rotation), flags);
            int stride = PdfiumNative.FPDFBitmap_GetStride(bmp);
            // 다 쓴 버퍼를 다시 받아 쓴다(PdfBitmap.Dispose). 수십 MB 배열을 매번 새로 만들지 않는다.
            int bytes = checked(stride * pixelHeight);
            var pixels = PixelBufferPool.Rent(bytes);
            Marshal.Copy((nint)PdfiumNative.FPDFBitmap_GetBuffer(bmp), pixels, 0, bytes);
            return new PdfBitmap(pixelWidth, pixelHeight, stride, pixels);
        }
        finally
        {
            PdfiumNative.FPDFBitmap_Destroy(bmp);
            PdfiumNative.FPDF_ClosePage(page);
        }
    }

    /// <summary>인쇄용으로 그린다(화면용 글자 다듬기를 끄고, 인쇄에만 보이는 주석을 따른다).</summary>
    public Task<PdfBitmap> RenderForPrintAsync(int index, int pixelWidth, int pixelHeight)
        => _queue.Run(() => Render(index, pixelWidth, pixelHeight, PdfiumNative.FPDF_ANNOT | PdfiumNative.FPDF_PRINTING));

    private void ReleaseNative()
    {
        if (_access != null) { NativeMemory.Free(_access); _access = null; }
        if (_streamHandle.IsAllocated) _streamHandle.Free();
        _stream?.Dispose();
        _stream = null;
    }

    public void Dispose()
    {
        _queue.Run(() =>
        {
            if (_doc != 0) { PdfiumNative.FPDF_CloseDocument(_doc); _doc = 0; }
            ReleaseNative();
        }).Wait(2000);
    }
}
