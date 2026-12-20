namespace DdoddoPDF.Core;

/// <summary>쪽 위의 네모. 단위는 포인트, 원점은 화면에 보이는 쪽의 왼쪽 위.</summary>
public readonly record struct TextRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>찾은 곳 하나. Start·Count 는 그 쪽의 글자 번호.</summary>
public sealed record SearchMatch(int PageIndex, int Start, int Count, IReadOnlyList<TextRect> Rects);

/// <summary>한 쪽의 글자 위치. 마우스가 글자 위에 있는지 화면 스레드에서 바로 알아내는 데 쓴다.</summary>
public sealed class PageText(IReadOnlyList<TextRect> boxes)
{
    /// <summary>글자 번호 순서의 네모. 줄바꿈처럼 모양이 없는 글자는 크기가 0.</summary>
    public IReadOnlyList<TextRect> Boxes { get; } = boxes;

    /// <summary>그 위치에 있는 글자 번호. 없으면 -1.</summary>
    public int HitTest(double x, double y, double tolerance = 1.5)
    {
        for (int i = 0; i < Boxes.Count; i++)
        {
            var b = Boxes[i];
            if (b.Width > 0 && b.Height > 0 && x >= b.X - tolerance && x <= b.Right + tolerance
                && y >= b.Y - tolerance && y <= b.Bottom + tolerance) return i;
        }
        return -1;
    }

    /// <summary>가장 가까운 글자 번호(같은 줄을 먼저). 글자가 없으면 -1. 끌어서 고를 때 쓴다.</summary>
    public int Nearest(double x, double y)
    {
        int best = -1;
        double bestScore = double.MaxValue;
        for (int i = 0; i < Boxes.Count; i++)
        {
            var b = Boxes[i];
            if (b.Width <= 0 || b.Height <= 0) continue;
            double dx = Math.Max(0, Math.Max(b.X - x, x - b.Right));
            double dy = Math.Max(0, Math.Max(b.Y - y, y - b.Bottom));
            double score = dy * 1000 + dx;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }
}
