using System.Text;

namespace DdoddoPDF.Core.Ai;

/// <summary>쪽 안에서 찾은 인용. Start·Count 는 PDFium 글자 번호. Exact 가 아니면 일부만 맞았다.</summary>
public readonly record struct QuoteMatch(int Start, int Count, bool Exact);

/// <summary>
/// 모델이 따온 문구를 쪽의 글자에서 찾는다. 줄바꿈·빈칸·대소문자·따옴표 모양 차이는 무시한다.
/// </summary>
public static class QuoteLocator
{
    private const int MinPartial = 8;
    private const int MaxPageChars = 200_000, MaxQuoteChars = 400;

    /// <param name="codePoints">글자 번호 순서의 유니코드 값(<see cref="PdfDocument.GetPageCodePointsAsync"/>).</param>
    public static QuoteMatch? Find(IReadOnlyList<int> codePoints, string quote)
    {
        ArgumentNullException.ThrowIfNull(codePoints);
        ArgumentNullException.ThrowIfNull(quote);

        var page = new StringBuilder();
        var at = new List<int>();   // 정리한 글자가 온 곳의 글자 번호
        for (int i = 0; i < codePoints.Count && page.Length < MaxPageChars; i++)
        {
            int before = page.Length;
            Fold(page, codePoints[i]);
            for (int k = before; k < page.Length; k++) at.Add(i);
        }

        var needleBuilder = new StringBuilder();
        foreach (var rune in quote.EnumerateRunes())
        {
            if (needleBuilder.Length >= MaxQuoteChars) break;
            Fold(needleBuilder, rune.Value);
        }
        string needle = needleBuilder.ToString(), hay = page.ToString();
        if (needle.Length == 0 || hay.Length == 0) return null;

        int start = hay.IndexOf(needle, StringComparison.Ordinal);
        if (start >= 0) return Match(at, start, needle.Length, exact: true);

        // 모델이 조금 바꿔 적었으면 가장 긴 같은 부분을 쓴다. 너무 짧으면 엉뚱한 곳이므로 버린다.
        var (best, length) = LongestCommon(hay, needle);
        return length >= Math.Max(MinPartial, (int)Math.Ceiling(needle.Length * 0.4)) ? Match(at, best, length, exact: false) : null;
    }

    private static QuoteMatch Match(List<int> at, int start, int length, bool exact)
    {
        int first = at[start], last = at[start + length - 1];
        return new QuoteMatch(first, last - first + 1, exact);
    }

    private static void Fold(StringBuilder sb, int codePoint)
    {
        if (codePoint is <= 0 or > 0x10FFFF or 0xFFFE or 0xFFFF or 0x00AD or 0xFEFF) return;
        if (codePoint is >= 0xD800 and <= 0xDFFF) { sb.Append((char)codePoint); return; }
        string s = char.ConvertFromUtf32(codePoint);
        try { s = s.Normalize(NormalizationForm.FormKC); }   // 합자(ﬁ)·전각 글자
        catch (ArgumentException) { }
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) continue;
            sb.Append(c switch
            {
                '\u2018' or '\u2019' or '\u201B' => '\'',
                '\u201C' or '\u201D' or '\u201F' => '"',
                >= '\u2010' and <= '\u2015' or '\u2212' => '-',
                _ => char.ToLowerInvariant(c),
            });
        }
    }

    private static (int Start, int Length) LongestCommon(string hay, string needle)
    {
        var row = new int[needle.Length + 1];
        int best = 0, end = 0;
        for (int i = 0; i < hay.Length; i++)
            for (int j = needle.Length; j > 0; j--)
            {
                row[j] = hay[i] == needle[j - 1] ? row[j - 1] + 1 : 0;
                if (row[j] > best) { best = row[j]; end = i + 1; }
            }
        return (end - best, best);
    }
}
