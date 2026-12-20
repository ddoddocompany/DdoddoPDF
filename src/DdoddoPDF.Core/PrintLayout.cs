namespace DdoddoPDF.Core;

/// <summary>인쇄할 때 쪽을 용지의 어디에 얼마만 하게 놓을지. 단위는 부르는 쪽에 맞춘다.</summary>
public readonly record struct PrintPlacement(double X, double Y, double Width, double Height, bool Rotated)
{
    /// <summary>
    /// 비율을 지키며 인쇄 영역에 꽉 차게, 가운데에 놓는다. 쪽과 용지의 방향이 다르면 90도 돌린다.
    /// Width·Height 는 용지 위에서 차지하는 크기(돌린 뒤)이다.
    /// </summary>
    public static PrintPlacement Fit(double pageWidth, double pageHeight,
        double areaX, double areaY, double areaWidth, double areaHeight)
    {
        bool rotated = pageWidth != pageHeight && areaWidth != areaHeight
            && (pageWidth > pageHeight) != (areaWidth > areaHeight);
        double w = rotated ? pageHeight : pageWidth;
        double h = rotated ? pageWidth : pageHeight;
        double scale = Math.Min(areaWidth / w, areaHeight / h);
        w *= scale;
        h *= scale;
        return new(areaX + (areaWidth - w) / 2, areaY + (areaHeight - h) / 2, w, h, rotated);
    }
}
