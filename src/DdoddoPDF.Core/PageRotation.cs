namespace DdoddoPDF.Core;

/// <summary>보기 회전(시계 방향 90도 단위, 0-3)에 따른 좌표 변환. 원본 PDF 는 바뀌지 않는다.</summary>
public static class PageRotation
{
    public static int Normalize(int quarterTurns) => ((quarterTurns % 4) + 4) % 4;

    /// <summary>회전한 뒤 쪽의 가로·세로. 90도·270도면 서로 바뀐다.</summary>
    public static (double Width, double Height) DisplaySize(int rotation, double width, double height)
        => Normalize(rotation) % 2 == 1 ? (height, width) : (width, height);

    /// <summary>회전 전 쪽 위의 점(왼쪽 위 기준)이 회전한 쪽에서 놓이는 자리.</summary>
    public static (double X, double Y) ToDisplay(int rotation, double width, double height, double x, double y)
        => Normalize(rotation) switch
        {
            1 => (height - y, x),
            2 => (width - x, height - y),
            3 => (y, width - x),
            _ => (x, y),
        };

    /// <summary>ToDisplay 의 반대. 회전한 쪽 위의 점이 회전 전 쪽의 어디인지.</summary>
    public static (double X, double Y) ToPage(int rotation, double width, double height, double dx, double dy)
        => Normalize(rotation) switch
        {
            1 => (dy, height - dx),
            2 => (width - dx, height - dy),
            3 => (width - dy, dx),
            _ => (dx, dy),
        };
}
