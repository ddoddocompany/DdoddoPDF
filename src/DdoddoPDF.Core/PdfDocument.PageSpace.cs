using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

/// <summary>
/// 화면에 보이는 쪽(포인트, 왼쪽 위 기준)과 PDF 안쪽 좌표의 관계. PDF 좌표 = Origin + x·AxisX + y·AxisY.
/// 쪽 자체의 회전(/Rotate)과 잘라낸 영역(CropBox)이 여기에 모두 담긴다.
/// </summary>
public readonly record struct PageSpace(
    (double X, double Y) Origin, (double X, double Y) AxisX, (double X, double Y) AxisY)
{
    public (double X, double Y) ToPdf(double x, double y)
        => (Origin.X + x * AxisX.X + y * AxisY.X, Origin.Y + x * AxisX.Y + y * AxisY.Y);
}

public sealed unsafe partial class PdfDocument
{
    public Task<PageSpace> GetPageSpaceAsync(int index)
        => _queue.Run(() =>
        {
            if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
            nint page = PdfiumNative.FPDF_LoadPage(_doc, index);
            if (page == 0) throw new PdfException($"{index + 1}쪽을 읽을 수 없습니다.");
            try
            {
                var (w, h) = PageSizes[index];
                int sw = (int)Math.Round(w * DeviceScale), sh = (int)Math.Round(h * DeviceScale);
                var origin = Map(page, sw, sh, 0, 0);
                var right = Map(page, sw, sh, sw, 0);
                var bottom = Map(page, sw, sh, 0, sh);
                return new PageSpace(origin,
                    ((right.X - origin.X) / w, (right.Y - origin.Y) / w),
                    ((bottom.X - origin.X) / h, (bottom.Y - origin.Y) / h));
            }
            finally { PdfiumNative.FPDF_ClosePage(page); }
        });

    private static (double X, double Y) Map(nint page, int sizeX, int sizeY, int deviceX, int deviceY)
    {
        double x, y;
        if (PdfiumNative.FPDF_DeviceToPage(page, 0, 0, sizeX, sizeY, 0, deviceX, deviceY, &x, &y) == 0)
            throw new PdfException("쪽 좌표를 계산할 수 없습니다.");
        return (x, y);
    }

    /// <summary>암호화(열람·편집 제한 포함)가 걸린 문서인가.</summary>
    public Task<bool> IsEncryptedAsync()
        => _queue.Run(() =>
        {
            if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
            return PdfiumNative.FPDF_GetSecurityHandlerRevision(_doc) >= 0;
        });
}
