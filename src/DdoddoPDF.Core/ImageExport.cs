namespace DdoddoPDF.Core;

/// <summary>쪽을 그림으로 내보낼 때의 해상도와 메모리 상한.</summary>
public static class ImageExport
{
    public const double DefaultDpi = 200;
    public const int MaxSide = 8000;
    public const long MaxPixels = 32_000_000;      // 32비트 그림으로 약 122MB

    /// <summary>
    /// 너비·높이(어떤 단위든)에 scale(픽셀/단위)을 곱했을 때 한 변과 전체 화소 수가 상한을 넘지 않도록 줄인 배율.
    /// </summary>
    public static double LimitScale(double width, double height, double scale)
    {
        if (!(width > 0) || !(height > 0) || !(scale > 0)) return 0;
        scale = Math.Min(scale, MaxSide / Math.Max(width, height));
        return Math.Min(scale, Math.Sqrt(MaxPixels / (width * height)));
    }

    /// <summary>쪽 전체(포인트)를 dpi 로 내보낼 때의 픽셀 크기. 상한을 넘으면 비율을 지키며 줄인다.</summary>
    public static (int Width, int Height) PagePixelSize(double widthPt, double heightPt, double dpi = DefaultDpi)
    {
        double s = LimitScale(widthPt, heightPt, dpi / 72);
        // 내림: 반올림으로 상한을 넘지 않게 한다.
        return (Math.Max(1, (int)Math.Floor(widthPt * s + 1e-6)), Math.Max(1, (int)Math.Floor(heightPt * s + 1e-6)));
    }
}
