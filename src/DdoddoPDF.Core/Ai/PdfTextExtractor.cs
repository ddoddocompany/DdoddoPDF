using System.Globalization;
using System.Text;

namespace DdoddoPDF.Core.Ai;

/// <summary>
/// 뽑아낸 글. <see cref="ExceedsLimit"/> 이면 <see cref="Text"/> 는 비어 있다(보내지 말고 구간을 좁혀야 한다).
/// CharCount 는 쪽 표시와 빈칸을 뺀 본문 글자 수.
/// </summary>
public sealed record ExtractedText(string Text, int StartPage, int EndPage, int PageCount, int CharCount,
    int EstimatedTokens, bool ExceedsLimit)
{
    /// <summary>글자를 뽑을 수 있는 문서인가. 스캔한 그림 PDF 는 false.</summary>
    public bool HasText => CharCount >= PdfTextExtractor.MinTextChars;

    public string RangeLabel => StartPage == EndPage ? $"{StartPage}쪽" : $"{StartPage}-{EndPage}쪽";
}

/// <summary>PDFium 으로 쪽별 글자를 뽑아 <c>[PAGE N]</c> 형식으로 만든다. 쪽 번호는 1부터.</summary>
public static class PdfTextExtractor
{
    public const int MaxPages = 300;
    public const int MaxChars = 350_000;
    public const int MinTextChars = 20;
    /// <summary>"현재 쪽 주변"이 앞뒤로 담는 쪽 수.</summary>
    public const int NearbyRadius = 10;

    /// <summary>startPage-endPage(1부터, 둘 다 포함)를 뽑는다. 상한을 넘으면 읽기를 멈추고 ExceedsLimit 로 알린다.</summary>
    public static async Task<ExtractedText> ExtractAsync(PdfDocument doc, int startPage, int endPage, CancellationToken cancellationToken = default,
        int maxChars = MaxChars)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int count = doc.PageCount;
        if (count == 0) return new ExtractedText("", 0, 0, 0, 0, 0, false);
        if (startPage > endPage) (startPage, endPage) = (endPage, startPage);
        startPage = Math.Clamp(startPage, 1, count);
        endPage = Math.Clamp(endPage, 1, count);
        var tooLarge = new ExtractedText("", startPage, endPage, count, 0, 0, true);
        if (endPage - startPage + 1 > MaxPages) return tooLarge;

        var sb = new StringBuilder();
        int chars = 0;
        for (int page = startPage; page <= endPage; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string body = await ReadPageAsync(doc, page).ConfigureAwait(false);
            chars += CountContent(body);
            AppendPage(sb, page, body);
            if (sb.Length > maxChars) return tooLarge;
        }
        string text = sb.ToString();
        return new ExtractedText(text, startPage, endPage, count, chars, EstimateTokens(text), false);
    }

    /// <summary>현재 쪽에서 앞뒤로 넓혀 가며 뽑는다. 글이 많으면 상한 안에 드는 만큼만 담는다.</summary>
    public static async Task<ExtractedText> ExtractNearbyAsync(PdfDocument doc, int currentPage, int radius = NearbyRadius,
        CancellationToken cancellationToken = default, int maxChars = MaxChars)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int count = doc.PageCount;
        if (count == 0) return new ExtractedText("", 0, 0, 0, 0, 0, false);
        currentPage = Math.Clamp(currentPage, 1, count);

        var pages = new SortedDictionary<int, string>();
        int length = 0;
        // 가까운 쪽부터: 현재, +1, -1, +2, -2, …
        for (int step = 0; step <= radius; step++)
        {
            foreach (int page in step == 0 ? [currentPage] : new[] { currentPage + step, currentPage - step })
            {
                if (page < 1 || page > count || pages.Count >= MaxPages) continue;
                cancellationToken.ThrowIfCancellationRequested();
                string body = await ReadPageAsync(doc, page).ConfigureAwait(false);
                int added = body.Length + 16;
                if (length + added > maxChars)
                {
                    if (pages.Count == 0) return new ExtractedText("", currentPage, currentPage, count, 0, 0, true);
                    goto done;   // 여기서 멈춰야 쪽 번호가 이어진다
                }
                length += added;
                pages[page] = body;
            }
        }
    done:
        var sb = new StringBuilder();
        foreach (var (page, body) in pages) AppendPage(sb, page, body);
        string text = sb.ToString();
        return new ExtractedText(text, pages.Keys.First(), pages.Keys.Last(), count, pages.Values.Sum(CountContent), EstimateTokens(text), false);
    }

    private static async Task<string> ReadPageAsync(PdfDocument doc, int page)
    {
        try { return Normalize(await doc.GetPlainTextAsync(page - 1).ConfigureAwait(false)); }
        catch (PdfException) { return ""; }   // 한 쪽을 못 읽어도 나머지는 보낸다
    }

    private static void AppendPage(StringBuilder sb, int page, string body)
    {
        if (sb.Length > 0) sb.Append('\n');
        sb.Append(CultureInfo.InvariantCulture, $"[PAGE {page}]\n").Append(body);
    }

    private static int CountContent(string text) => text.Count(c => !char.IsWhiteSpace(c));

    /// <summary>이어진 빈칸은 한 칸, 이어진 줄바꿈은 한 줄로 줄이고 제어 문자는 버린다.</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder(text.Length);
        bool space = false, newline = false;
        foreach (char c in text)
        {
            if (c is '\n' or '\r' or '\u2028' or '\u2029') { newline = true; continue; }
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (char.IsControl(c) || c is '\uFFFE' or '\uFEFF' or '\u00AD') continue;
            if (sb.Length > 0)
            {
                if (newline) sb.Append('\n');
                else if (space) sb.Append(' ');
            }
            space = newline = false;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>대략의 토큰 수. 영문은 4글자, 한글 등은 1.5글자를 하나로 친다.</summary>
    public static int EstimateTokens(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int ascii = text.Count(char.IsAscii);
        return (int)Math.Ceiling(ascii / 4.0 + (text.Length - ascii) / 1.5);
    }
}
