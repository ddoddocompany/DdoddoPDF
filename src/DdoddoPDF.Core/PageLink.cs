namespace DdoddoPDF.Core;

/// <summary>쪽 위의 링크 하나. Rect 는 TextRect 와 같은 좌표(포인트, 보이는 쪽의 왼쪽 위 기준).</summary>
/// <param name="TargetPage">같은 문서 안의 쪽(0부터). 웹 링크면 -1.</param>
/// <param name="Uri">웹 링크 주소. 문서 안 링크면 null.</param>
public sealed record PageLink(TextRect Rect, int TargetPage, string? Uri)
{
    public bool IsInternal => TargetPage >= 0;

    /// <summary>그 위치에 있는 링크(겹치면 나중 것). 없으면 null.</summary>
    public static PageLink? HitTest(IReadOnlyList<PageLink> links, double x, double y)
    {
        for (int i = links.Count - 1; i >= 0; i--)
        {
            var r = links[i].Rect;
            if (x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom) return links[i];
        }
        return null;
    }

    /// <summary>열어도 되는 주소인가: http, https, mailto 만.</summary>
    public static bool IsOpenableUri(string? uri)
        => System.Uri.TryCreate(uri?.Trim(), UriKind.Absolute, out var u)
           && (u.Scheme == System.Uri.UriSchemeHttp || u.Scheme == System.Uri.UriSchemeHttps || u.Scheme == System.Uri.UriSchemeMailto);
}
