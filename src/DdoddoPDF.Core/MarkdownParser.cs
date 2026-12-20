using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DdoddoPDF.Core;

// ---------- 문서 구조(화면과 무관) ----------

public abstract record MdInline;
public sealed record MdText(string Text) : MdInline;
public sealed record MdCode(string Text) : MdInline;
public sealed record MdStrong(IReadOnlyList<MdInline> Children) : MdInline;
public sealed record MdEmphasis(IReadOnlyList<MdInline> Children) : MdInline;
public sealed record MdStrike(IReadOnlyList<MdInline> Children) : MdInline;
/// <summary>링크. IsSafe 가 false 면(http, https, mailto 가 아니면) 화면에서 눌러 열 수 없는 글자로만 보여 준다.</summary>
public sealed record MdLink(IReadOnlyList<MdInline> Children, string Url, bool IsSafe) : MdInline;
public sealed record MdImage(string Alt, string Source) : MdInline;
public sealed record MdLineBreak : MdInline;

public abstract record MdBlock;
public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;
public sealed record MdCodeBlock(string Language, string Text) : MdBlock;
public sealed record MdRule : MdBlock;
public sealed record MdListItem(IReadOnlyList<MdBlock> Blocks, bool? Checked);
public sealed record MdList(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;
public enum MdAlign { None, Left, Center, Right }
public sealed record MdTable(
    IReadOnlyList<MdAlign> Aligns,
    IReadOnlyList<IReadOnlyList<MdInline>> Header,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;

public sealed record MarkdownDocument(IReadOnlyList<MdBlock> Blocks);

/// <summary>마크다운 파일을 글자로 읽는다. UTF-8(BOM 있든 없든), UTF-16, 그 밖에는 기본 인코딩(한국어 윈도우는 CP949).</summary>
public static class MarkdownFile
{
    public const long MaxBytes = 10 * 1024 * 1024;

    public static bool IsMarkdownPath(string? path)
    {
        string ext = Path.GetExtension(path ?? "");
        return ext.Equals(".md", StringComparison.OrdinalIgnoreCase) || ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase);
    }

    public static string ReadAllText(string path)
    {
        if (new FileInfo(path).Length > MaxBytes) throw new IOException("파일이 너무 커서 열 수 없어요(10MB 넘음).");
        return Decode(File.ReadAllBytes(path));
    }

    public static string Decode(ReadOnlySpan<byte> bytes, Encoding? fallback = null)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return (fallback ?? DefaultFallback()).GetString(bytes); }
    }

    private static Encoding DefaultFallback()
    {
        var provider = CodePagesEncodingProvider.Instance;
        int ansi = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
        foreach (int cp in new[] { ansi, 949 })
        {
            if (cp <= 0) continue;
            var enc = provider.GetEncoding(cp, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
            if (enc != null) return enc;
        }
        return Encoding.Latin1;
    }
}

/// <summary>문서 안의 상대 경로 <c>.md</c> 링크(예: <c>docs/guide.md</c>, <c>./notes.md</c>, <c>../README.md</c>)를 안전하게 풀어 준다.</summary>
public static class MarkdownLinks
{
    /// <summary>
    /// 주소가 "문서 폴더 기준 상대 경로의 마크다운 파일"처럼 생겼는지만 본다(파일이 있는지는 보지 않는다).
    /// 웹·file:·javascript: 같은 스킴, 드라이브 문자, 절대 경로, 네트워크(UNC) 경로, 제어 문자가 든 주소는 모두 거절한다.
    /// 정규화한 상대 경로(역슬래시, 쪽 이동 #… 와 질의 ?… 는 뗀 것)를 돌려준다.
    /// </summary>
    public static bool TryGetRelativeMarkdownPath(string? url, out string relativePath)
    {
        relativePath = "";
        if (string.IsNullOrWhiteSpace(url)) return false;
        string s = url.Trim();
        if (s.Any(char.IsControl)) return false;
        int cut = s.IndexOfAny(['?', '#']);
        if (cut >= 0) s = s[..cut];
        if (s.Length == 0) return false;
        // 퍼센트 인코딩 뒤에 숨긴 문자를 걸러내려고 푼 뒤에 검사한다.
        try { s = Uri.UnescapeDataString(s); } catch (UriFormatException) { return false; }
        if (s.Any(char.IsControl)) return false;
        s = s.Replace('/', '\\');
        if (s.Contains(':') || s.StartsWith('\\') || Path.IsPathRooted(s)) return false;   // 스킴·드라이브·절대·UNC
        if (s.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || s.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0) return false;
        if (!MarkdownFile.IsMarkdownPath(s)) return false;
        relativePath = s;
        return true;
    }

    /// <summary>
    /// <see cref="TryGetRelativeMarkdownPath"/> 를 통과하고, 문서 폴더 기준으로 풀었을 때 실제 있는 마크다운 파일이면 전체 경로를 돌려준다.
    /// 폴더 링크(디렉터리)나 없는 파일은 거절한다.
    /// </summary>
    public static bool TryResolve(string baseDirectory, string? url, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(baseDirectory) || !TryGetRelativeMarkdownPath(url, out string rel)) return false;
        try
        {
            string full = Path.GetFullPath(Path.Combine(baseDirectory, rel));
            if (!MarkdownFile.IsMarkdownPath(full) || !File.Exists(full)) return false;
            fullPath = full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// 작은 마크다운 해석기(외부 패키지 없음). 제목·문단·굵게·기울임·취소선·인라인 코드·목록·인용·가로선·코드 블록·표·링크·그림을 읽는다.
/// 깨진 문법이나 빈 글은 예외 없이 글자 그대로 보여 주는 쪽으로 처리한다.
/// </summary>
public static class MarkdownParser
{
    public static MarkdownDocument Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new MarkdownDocument([]);
        var parser = new Impl();
        return new MarkdownDocument(parser.Run(text));
    }

    /// <summary>글자만 뽑는다(그림은 대체 글, 줄바꿈은 공백).</summary>
    public static string PlainText(IEnumerable<MdInline> inlines)
    {
        var sb = new StringBuilder();
        void Walk(IEnumerable<MdInline> list)
        {
            foreach (var n in list)
            {
                switch (n)
                {
                    case MdText t: sb.Append(t.Text); break;
                    case MdCode c: sb.Append(c.Text); break;
                    case MdStrong s: Walk(s.Children); break;
                    case MdEmphasis e: Walk(e.Children); break;
                    case MdStrike k: Walk(k.Children); break;
                    case MdLink l: Walk(l.Children); break;
                    case MdImage im: sb.Append(im.Alt); break;
                    case MdLineBreak: sb.Append(' '); break;
                }
            }
        }
        Walk(inlines);
        return sb.ToString();
    }

    private sealed class Impl
    {
        private const int MaxBlockDepth = 24;
        private const int MaxInlineDepth = 12;
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

        private static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant, Timeout);

        private static readonly Regex FenceRx = R(@"^( {0,3})(`{3,}|~{3,})(.*)$");
        private static readonly Regex AtxRx = R(@"^ {0,3}(#{1,6})(?:[ \t]+(.*))?$");
        private static readonly Regex HrRx = R(@"^ {0,3}(?:(?:\*[ \t]*){3,}|(?:-[ \t]*){3,}|(?:_[ \t]*){3,})$");
        private static readonly Regex QuoteRx = R(@"^ {0,3}>[ ]?(.*)$");
        private static readonly Regex ListRx = R(@"^( {0,3})([-+*]|\d{1,9}[.)])( +|$)(.*)$");
        private static readonly Regex SetextRx = R(@"^ {0,3}(=+|-+)[ \t]*$");
        private static readonly Regex DelimRowRx = R(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$");
        private static readonly Regex TaskRx = R(@"^\[([ xX])\](?:\s+|$)");
        private static readonly Regex DefRx = R(@"^ {0,3}\[((?:[^\]\\]|\\.)+)\]:[ \t]*(<[^>]*>|\S+)(?:[ \t]+(?:""[^""]*""|'[^']*'|\([^)]*\)))?[ \t]*$");
        private static readonly Regex EntityRx = R(@"\G&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});");
        private static readonly Regex AutoLinkRx = R(@"\G<([A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*)>");
        private static readonly Regex EmailRx = R(@"\G<([^\s@<>]+@[^\s@<>]+\.[^\s@<>]+)>");
        private static readonly Regex TagRx = R(@"\G<(/?)([A-Za-z][A-Za-z0-9\-]*)((?:\s+[^<>]*?)?)\s*(/?)>");
        private static readonly Regex SrcRx = R(@"\bsrc\s*=\s*(?:""([^""]*)""|'([^']*)')");
        private static readonly Regex AltRx = R(@"\balt\s*=\s*(?:""([^""]*)""|'([^']*)')");

        private readonly Dictionary<string, string> _defs = new();

        public IReadOnlyList<MdBlock> Run(string text)
        {
            var lines = SplitLines(text);
            lines = ExtractDefinitions(lines);
            return ParseBlocks(lines, 0);
        }

        // ---------- 줄 나누기 ----------

        private static List<string> SplitLines(string text)
        {
            if (text.Length > 0 && text[0] == '﻿') text = text[1..];
            text = text.Replace("\0", "�").Replace("\r\n", "\n").Replace('\r', '\n');
            var result = new List<string>();
            foreach (var raw in text.Split('\n')) result.Add(ExpandLeadingTabs(raw));
            return result;
        }

        private static string ExpandLeadingTabs(string line)
        {
            int k = 0;
            while (k < line.Length && (line[k] == ' ' || line[k] == '\t')) k++;
            if (line.IndexOf('\t', 0, k) < 0) return line;
            var sb = new StringBuilder();
            int col = 0;
            for (int j = 0; j < k; j++)
            {
                if (line[j] == '\t') { int add = 4 - col % 4; sb.Append(' ', add); col += add; }
                else { sb.Append(' '); col++; }
            }
            return sb.Append(line, k, line.Length - k).ToString();
        }

        private static string NormalizeLabel(string label)
            => Regex.Replace(label.Trim(), @"\s+", " ").ToLowerInvariant();

        /// <summary>`[이름]: 주소` 형태의 줄을 모아 두고 본문에서는 뺀다(코드 블록 안은 제외).</summary>
        private List<string> ExtractDefinitions(List<string> lines)
        {
            var result = new List<string>(lines.Count);
            char fenceChar = '\0';
            int fenceLen = 0;
            foreach (var line in lines)
            {
                var fm = FenceRx.Match(line);
                if (fenceChar != '\0')
                {
                    if (fm.Success && fm.Groups[2].Value[0] == fenceChar && fm.Groups[2].Length >= fenceLen && string.IsNullOrWhiteSpace(fm.Groups[3].Value))
                        fenceChar = '\0';
                    result.Add(line);
                    continue;
                }
                if (fm.Success && IsFenceOpen(fm)) { fenceChar = fm.Groups[2].Value[0]; fenceLen = fm.Groups[2].Length; result.Add(line); continue; }
                bool prevBlank = result.Count == 0 || IsBlank(result[^1]);
                var dm = prevBlank ? DefRx.Match(line) : Match.Empty;
                if (dm.Success)
                {
                    string key = NormalizeLabel(dm.Groups[1].Value);
                    string dest = dm.Groups[2].Value;
                    if (dest.Length >= 2 && dest[0] == '<' && dest[^1] == '>') dest = dest[1..^1];
                    if (key.Length > 0) _defs.TryAdd(key, Unescape(dest));
                    continue;
                }
                result.Add(line);
            }
            return result;
        }

        // ---------- 블록 ----------

        private static bool IsBlank(string s) => string.IsNullOrWhiteSpace(s);

        private static int LeadingSpaces(string s)
        {
            int k = 0;
            while (k < s.Length && s[k] == ' ') k++;
            return k;
        }

        private static bool IsFenceOpen(Match fm)
            => fm.Groups[2].Value[0] != '`' || !fm.Groups[3].Value.Contains('`');

        private List<MdBlock> ParseBlocks(IReadOnlyList<string> lines, int depth)
        {
            var blocks = new List<MdBlock>();
            int i = 0;
            while (i < lines.Count)
            {
                string line = lines[i];
                if (IsBlank(line)) { i++; continue; }
                if (depth >= MaxBlockDepth)
                {
                    // 너무 깊게 겹친 글은 구조 없이 글자만 보여 준다.
                    string rest = string.Join("\n", lines.Skip(i).Select(l => l.Trim()).Where(l => l.Length > 0));
                    blocks.Add(new MdParagraph([new MdText(rest)]));
                    break;
                }
                var fence = FenceRx.Match(line);
                if (fence.Success && IsFenceOpen(fence)) { blocks.Add(ParseFence(lines, ref i, fence)); continue; }
                var atx = AtxRx.Match(line);
                if (atx.Success)
                {
                    blocks.Add(new MdHeading(atx.Groups[1].Length, ParseInline(StripClosingHashes(atx.Groups[2].Value.Trim()))));
                    i++;
                    continue;
                }
                if (HrRx.IsMatch(line)) { blocks.Add(new MdRule()); i++; continue; }
                if (line.TrimStart().StartsWith("<!--", StringComparison.Ordinal)) { SkipComment(lines, ref i); continue; }
                if (QuoteRx.IsMatch(line)) { blocks.Add(ParseQuote(lines, ref i, depth)); continue; }
                if (ListRx.IsMatch(line)) { blocks.Add(ParseList(lines, ref i, depth)); continue; }
                if (LeadingSpaces(line) >= 4) { blocks.Add(ParseIndentedCode(lines, ref i)); continue; }
                if (IsTableStart(lines, i)) { blocks.Add(ParseTable(lines, ref i)); continue; }
                blocks.Add(ParseParagraph(lines, ref i));
            }
            return blocks;
        }

        private static string StripClosingHashes(string c)
        {
            int k = c.Length;
            while (k > 0 && c[k - 1] == '#') k--;
            if (k == 0) return "";
            if (k < c.Length && (c[k - 1] == ' ' || c[k - 1] == '\t')) return c[..k].TrimEnd();
            return c;
        }

        private static void SkipComment(IReadOnlyList<string> lines, ref int i)
        {
            while (i < lines.Count)
            {
                bool end = lines[i].Contains("-->", StringComparison.Ordinal);
                i++;
                if (end) return;
            }
        }

        private static MdBlock ParseFence(IReadOnlyList<string> lines, ref int i, Match open)
        {
            int indent = open.Groups[1].Length;
            char ch = open.Groups[2].Value[0];
            int len = open.Groups[2].Length;
            string lang = open.Groups[3].Value.Trim();
            int sp = lang.IndexOfAny([' ', '\t']);
            if (sp >= 0) lang = lang[..sp];
            i++;
            var body = new List<string>();
            while (i < lines.Count)
            {
                var m = FenceRx.Match(lines[i]);
                if (m.Success && m.Groups[2].Value[0] == ch && m.Groups[2].Length >= len && string.IsNullOrWhiteSpace(m.Groups[3].Value))
                {
                    i++;
                    break;
                }
                string l = lines[i];
                int strip = Math.Min(indent, LeadingSpaces(l));
                body.Add(l[strip..]);
                i++;
            }
            return new MdCodeBlock(lang, string.Join("\n", body));
        }

        private static MdBlock ParseIndentedCode(IReadOnlyList<string> lines, ref int i)
        {
            var body = new List<string>();
            while (i < lines.Count)
            {
                string l = lines[i];
                if (IsBlank(l))
                {
                    int k = i;
                    while (k < lines.Count && IsBlank(lines[k])) k++;
                    if (k >= lines.Count || LeadingSpaces(lines[k]) < 4) break;
                    for (; i < k; i++) body.Add(lines[i].Length > 4 ? lines[i][4..] : "");
                    continue;
                }
                if (LeadingSpaces(l) < 4) break;
                body.Add(l[4..]);
                i++;
            }
            return new MdCodeBlock("", string.Join("\n", body));
        }

        private MdBlock ParseQuote(IReadOnlyList<string> lines, ref int i, int depth)
        {
            var inner = new List<string>();
            while (i < lines.Count)
            {
                string l = lines[i];
                var m = QuoteRx.Match(l);
                if (m.Success) { inner.Add(m.Groups[1].Value); i++; continue; }
                if (IsBlank(l)) break;
                // 앞 줄이 문단이면 `>` 없이 이어진 줄도 같은 인용으로 본다.
                if (inner.Count > 0 && !IsBlank(inner[^1]) && !StartsAnyBlock(l)) { inner.Add(l.TrimStart()); i++; continue; }
                break;
            }
            return new MdQuote(ParseBlocks(inner, depth + 1));
        }

        private static bool StartsAnyBlock(string l)
        {
            var f = FenceRx.Match(l);
            return (f.Success && IsFenceOpen(f)) || AtxRx.IsMatch(l) || HrRx.IsMatch(l) || QuoteRx.IsMatch(l) || ListRx.IsMatch(l);
        }

        private MdBlock ParseList(IReadOnlyList<string> lines, ref int i, int depth)
        {
            var first = ListRx.Match(lines[i]);
            string firstMarker = first.Groups[2].Value;
            bool ordered = char.IsDigit(firstMarker[0]);
            char delim = ordered ? firstMarker[^1] : firstMarker[0];
            int start = ordered ? int.Parse(firstMarker[..^1], CultureInfo.InvariantCulture) : 1;
            var items = new List<MdListItem>();

            while (i < lines.Count)
            {
                string line = lines[i];
                var m = ListRx.Match(line);
                if (!m.Success || HrRx.IsMatch(line)) break;
                string marker = m.Groups[2].Value;
                if (char.IsDigit(marker[0]) != ordered || (ordered ? marker[^1] : marker[0]) != delim) break;

                int markerIndent = m.Groups[1].Length;
                int spaces = m.Groups[3].Length;
                string content = m.Groups[4].Value;
                int contentIndent;
                if (content.Length == 0) contentIndent = markerIndent + marker.Length + 1;
                else if (spaces >= 5) { contentIndent = markerIndent + marker.Length + 1; content = new string(' ', spaces - 1) + content; }
                else contentIndent = markerIndent + marker.Length + spaces;

                var itemLines = new List<string> { content };
                i++;
                while (i < lines.Count)
                {
                    string l = lines[i];
                    if (IsBlank(l))
                    {
                        int k = i;
                        while (k < lines.Count && IsBlank(lines[k])) k++;
                        if (k >= lines.Count || LeadingSpaces(lines[k]) < contentIndent) break;
                        for (; i < k; i++) itemLines.Add("");
                        continue;
                    }
                    if (LeadingSpaces(l) >= contentIndent) { itemLines.Add(l[contentIndent..]); i++; continue; }
                    if (!IsBlank(itemLines[^1]) && !StartsAnyBlock(l)) { itemLines.Add(l.TrimStart()); i++; continue; }
                    break;
                }
                while (itemLines.Count > 1 && IsBlank(itemLines[^1])) itemLines.RemoveAt(itemLines.Count - 1);

                bool? check = null;
                var tm = TaskRx.Match(itemLines[0]);
                if (tm.Success)
                {
                    check = tm.Groups[1].Value != " ";
                    itemLines[0] = itemLines[0][tm.Length..];
                }
                items.Add(new MdListItem(ParseBlocks(itemLines, depth + 1), check));
            }
            return new MdList(ordered, start, items);
        }

        // ---------- 표 ----------

        private static bool IsTableStart(IReadOnlyList<string> lines, int i)
        {
            if (i + 1 >= lines.Count || !lines[i].Contains('|') || !lines[i + 1].Contains('-')) return false;
            if (!DelimRowRx.IsMatch(lines[i + 1])) return false;
            int cols = SplitRow(lines[i]).Count;
            return cols >= 1 && cols == SplitRow(lines[i + 1]).Count;
        }

        private static List<string> SplitRow(string line)
        {
            string t = line.Trim();
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool lastWasSep = false;
            for (int k = 0; k < t.Length; k++)
            {
                char c = t[k];
                if (c == '\\' && k + 1 < t.Length)
                {
                    if (t[k + 1] == '|') sb.Append('|'); else sb.Append(c).Append(t[k + 1]);
                    k++;
                    lastWasSep = false;
                }
                else if (c == '|') { cells.Add(sb.ToString().Trim()); sb.Clear(); lastWasSep = true; }
                else { sb.Append(c); lastWasSep = false; }
            }
            if (!lastWasSep) cells.Add(sb.ToString().Trim());
            if (t.StartsWith('|') && cells.Count > 0) cells.RemoveAt(0);
            return cells;
        }

        private MdBlock ParseTable(IReadOnlyList<string> lines, ref int i)
        {
            var headerCells = SplitRow(lines[i]);
            int cols = headerCells.Count;
            var aligns = new List<MdAlign>();
            foreach (var d in SplitRow(lines[i + 1]))
            {
                bool l = d.StartsWith(':'), r = d.EndsWith(':');
                aligns.Add(l && r ? MdAlign.Center : r ? MdAlign.Right : l ? MdAlign.Left : MdAlign.None);
            }
            var header = headerCells.Select(c => ParseInline(c)).ToList();
            i += 2;
            var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>();
            while (i < lines.Count && !IsBlank(lines[i]) && lines[i].Contains('|') && !StartsAnyBlockForTable(lines[i]))
            {
                var cells = SplitRow(lines[i]);
                var row = new List<IReadOnlyList<MdInline>>();
                for (int c = 0; c < cols; c++) row.Add(c < cells.Count ? ParseInline(cells[c]) : []);
                rows.Add(row);
                i++;
            }
            return new MdTable(aligns, header, rows);
        }

        private static bool StartsAnyBlockForTable(string l)
        {
            var f = FenceRx.Match(l);
            return (f.Success && IsFenceOpen(f)) || AtxRx.IsMatch(l) || QuoteRx.IsMatch(l);
        }

        // ---------- 문단 ----------

        private bool InterruptsParagraph(IReadOnlyList<string> lines, int i)
        {
            string l = lines[i];
            var f = FenceRx.Match(l);
            if (f.Success && IsFenceOpen(f)) return true;
            if (AtxRx.IsMatch(l) || HrRx.IsMatch(l) || QuoteRx.IsMatch(l)) return true;
            if (l.TrimStart().StartsWith("<!--", StringComparison.Ordinal)) return true;
            var lm = ListRx.Match(l);
            if (lm.Success && lm.Groups[4].Value.Length > 0)
            {
                string marker = lm.Groups[2].Value;
                if (!char.IsDigit(marker[0]) || marker[..^1] == "1") return true;
            }
            return IsTableStart(lines, i);
        }

        private MdBlock ParseParagraph(IReadOnlyList<string> lines, ref int i)
        {
            var para = new List<string> { lines[i].TrimStart() };
            i++;
            while (i < lines.Count)
            {
                string l = lines[i];
                if (IsBlank(l)) break;
                var sm = SetextRx.Match(l);
                if (sm.Success)
                {
                    i++;
                    return new MdHeading(sm.Groups[1].Value[0] == '=' ? 1 : 2, ParseInline(JoinParagraph(para)));
                }
                if (InterruptsParagraph(lines, i)) break;
                para.Add(l.TrimStart());
                i++;
            }
            return new MdParagraph(ParseInline(JoinParagraph(para)));
        }

        private static string JoinParagraph(List<string> para)
        {
            para[^1] = para[^1].TrimEnd();
            return string.Join("\n", para);
        }

        // ---------- 인라인 ----------

        private sealed class Delim
        {
            public char Ch;
            public int Count, Orig;
            public bool CanOpen, CanClose;
        }

        private static bool IsAsciiPunct(char c) => c < 128 && (char.IsPunctuation(c) || char.IsSymbol(c));

        private static bool IsPunct(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder();
            for (int k = 0; k < s.Length; k++)
            {
                if (s[k] == '\\' && k + 1 < s.Length && IsAsciiPunct(s[k + 1])) { sb.Append(s[k + 1]); k++; }
                else sb.Append(s[k]);
            }
            return sb.ToString();
        }

        private IReadOnlyList<MdInline> ParseInline(string s, int depth = 0, bool inLink = false)
        {
            if (s.Length == 0) return [];
            if (depth > MaxInlineDepth) return [new MdText(s)];

            var toks = new List<object>();
            var sb = new StringBuilder();
            void Flush()
            {
                if (sb.Length == 0) return;
                toks.Add(new MdText(sb.ToString()));
                sb.Clear();
            }
            void Add(MdInline item) { Flush(); toks.Add(item); }

            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\':
                        if (i + 1 < s.Length && s[i + 1] == '\n')
                        {
                            Add(new MdLineBreak());
                            i += 2;
                            while (i < s.Length && s[i] == ' ') i++;
                        }
                        else if (i + 1 < s.Length && IsAsciiPunct(s[i + 1])) { sb.Append(s[i + 1]); i += 2; }
                        else { sb.Append(c); i++; }
                        break;

                    case '\n':
                    {
                        int trailing = 0;
                        while (trailing < sb.Length && sb[sb.Length - 1 - trailing] == ' ') trailing++;
                        sb.Length -= trailing;
                        if (trailing >= 2) Add(new MdLineBreak());
                        else sb.Append(' ');
                        i++;
                        while (i < s.Length && s[i] == ' ') i++;
                        break;
                    }

                    case '`':
                    {
                        int n = RunLength(s, i, '`');
                        int close = FindCodeClose(s, i + n, n);
                        if (close < 0) { sb.Append('`', n); i += n; break; }
                        string code = s[(i + n)..close].Replace('\n', ' ');
                        if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim(' ').Length > 0) code = code[1..^1];
                        Add(new MdCode(code));
                        i = close + n;
                        break;
                    }

                    case '!':
                        if (i + 1 < s.Length && s[i + 1] == '[' && TryLink(s, i + 1, true, inLink, depth, out var img, out int imgEnd))
                        { Add(img); i = imgEnd; }
                        else { sb.Append(c); i++; }
                        break;

                    case '[':
                        if (!inLink && TryLink(s, i, false, inLink, depth, out var link, out int linkEnd)) { Add(link); i = linkEnd; }
                        else { sb.Append(c); i++; }
                        break;

                    case '<':
                        if (TryAngle(s, i, inLink, out var node, out int angleEnd))
                        {
                            if (node != null) Add(node);
                            i = angleEnd;
                        }
                        else { sb.Append(c); i++; }
                        break;

                    case '&':
                    {
                        var em = EntityRx.Match(s, i);
                        if (em.Success)
                        {
                            string decoded = WebUtility.HtmlDecode(em.Value);
                            if (decoded != em.Value)
                            {
                                sb.Append(decoded.Length > 0 && char.IsControl(decoded[0]) && decoded[0] != '\t' ? "�" : decoded);
                                i += em.Length;
                                break;
                            }
                        }
                        sb.Append(c);
                        i++;
                        break;
                    }

                    case '*':
                    case '_':
                    case '~':
                    {
                        int n = RunLength(s, i, c);
                        if (c == '~' && n < 2) { sb.Append(c, n); i += n; break; }
                        char prev = i > 0 ? s[i - 1] : ' ';
                        char next = i + n < s.Length ? s[i + n] : ' ';
                        bool prevWs = char.IsWhiteSpace(prev), nextWs = char.IsWhiteSpace(next);
                        bool prevP = IsPunct(prev), nextP = IsPunct(next);
                        bool left = !nextWs && (!nextP || prevWs || prevP);
                        bool right = !prevWs && (!prevP || nextWs || nextP);
                        var d = new Delim { Ch = c, Count = n, Orig = n };
                        if (c == '_') { d.CanOpen = left && (!right || prevP); d.CanClose = right && (!left || nextP); }
                        else { d.CanOpen = left; d.CanClose = right; }
                        Flush();
                        toks.Add(d);
                        i += n;
                        break;
                    }

                    case 'h':
                    case 'H':
                        if (!inLink && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && TryBareUrl(s, i, out var url, out int urlEnd))
                        { Add(url); i = urlEnd; }
                        else { sb.Append(c); i++; }
                        break;

                    default:
                        sb.Append(c);
                        i++;
                        break;
                }
            }
            Flush();
            ProcessEmphasis(toks);
            return ToInlines(toks);
        }

        private static int RunLength(string s, int i, char c)
        {
            int n = 0;
            while (i + n < s.Length && s[i + n] == c) n++;
            return n;
        }

        private static int FindCodeClose(string s, int from, int n)
        {
            int j = from;
            while (j < s.Length)
            {
                int k = s.IndexOf('`', j);
                if (k < 0) return -1;
                int m = RunLength(s, k, '`');
                if (m == n) return k;
                j = k + m;
            }
            return -1;
        }

        private static void ProcessEmphasis(List<object> toks)
        {
            int ci = 0;
            while (ci < toks.Count)
            {
                if (toks[ci] is not Delim closer || !closer.CanClose || closer.Count == 0) { ci++; continue; }
                int oi = -1;
                for (int j = ci - 1; j >= 0; j--)
                {
                    if (toks[j] is not Delim o || o.Ch != closer.Ch || !o.CanOpen || o.Count == 0) continue;
                    if (closer.Ch == '~')
                    {
                        if (o.Count < 2 || closer.Count < 2) continue;
                    }
                    else if ((o.CanClose || closer.CanOpen) && (o.Orig + closer.Orig) % 3 == 0 && !(o.Orig % 3 == 0 && closer.Orig % 3 == 0)) continue;
                    oi = j;
                    break;
                }
                if (oi < 0) { ci++; continue; }

                var opener = (Delim)toks[oi];
                int use = closer.Ch == '~' ? 2 : (opener.Count >= 2 && closer.Count >= 2 ? 2 : 1);
                var inner = ToInlines(toks.GetRange(oi + 1, ci - oi - 1));
                MdInline node = closer.Ch == '~' ? new MdStrike(inner) : use == 2 ? new MdStrong(inner) : new MdEmphasis(inner);
                toks.RemoveRange(oi + 1, ci - oi - 1);
                toks.Insert(oi + 1, node);
                opener.Count -= use;
                closer.Count -= use;
                ci = oi + 2;
                if (opener.Count == 0) { toks.RemoveAt(oi); ci--; }
                if (closer.Count == 0) toks.RemoveAt(ci);
            }
        }

        private static List<MdInline> ToInlines(List<object> toks)
        {
            var result = new List<MdInline>();
            foreach (var t in toks)
            {
                MdInline? n = t switch
                {
                    MdInline m => m,
                    Delim d when d.Count > 0 => new MdText(new string(d.Ch, d.Count)),
                    _ => null,
                };
                if (n == null) continue;
                if (n is MdText text && result.Count > 0 && result[^1] is MdText prev) result[^1] = new MdText(prev.Text + text.Text);
                else result.Add(n);
            }
            return result;
        }

        // ---------- 링크·그림 ----------

        private bool TryLink(string s, int start, bool image, bool inLink, int depth, out MdInline node, out int end)
        {
            node = null!;
            end = start;
            int close = FindClosingBracket(s, start);
            if (close < 0) return false;
            string label = s[(start + 1)..close];
            int p = close + 1;
            string? url = null;

            if (p < s.Length && s[p] == '(')
            {
                if (TryParseDest(s, p + 1, out url, out int endp)) p = endp;
                else if (!TryLenientDest(s, p + 1, out url, out p)) return false;
            }
            else if (_defs.Count > 0)
            {
                string key = label;
                int next = p;
                if (p < s.Length && s[p] == '[')
                {
                    int c2 = s.IndexOf(']', p + 1);
                    if (c2 < 0) return false;
                    string r = s[(p + 1)..c2];
                    if (r.Length > 0) key = r;
                    next = c2 + 1;
                }
                if (!_defs.TryGetValue(NormalizeLabel(key), out url)) return false;
                p = next;
            }
            else return false;

            end = p;
            if (image)
            {
                node = new MdImage(PlainText(ParseInline(label, depth + 1, true)), url);
                return true;
            }
            var children = ParseInline(label, depth + 1, true);
            node = new MdLink(children, url, PageLink.IsOpenableUri(url));
            return true;
        }

        private static int FindClosingBracket(string s, int start)
        {
            int depth = 0;
            for (int j = start; j < s.Length; j++)
            {
                char c = s[j];
                if (c == '\\') { j++; continue; }
                if (c == '`')
                {
                    int n = RunLength(s, j, '`');
                    int close = FindCodeClose(s, j + n, n);
                    j = close >= 0 ? close + n - 1 : j + n - 1;
                    continue;
                }
                if (c == '[') depth++;
                else if (c == ']' && --depth == 0) return j;
            }
            return -1;
        }

        private static bool TryParseDest(string s, int p, out string url, out int end)
        {
            url = "";
            end = p;
            while (p < s.Length && (s[p] == ' ' || s[p] == '\n')) p++;
            if (p >= s.Length) return false;
            if (s[p] == '<')
            {
                int q = p + 1;
                while (q < s.Length && s[q] != '>' && s[q] != '\n' && s[q] != '<') { if (s[q] == '\\') q++; q++; }
                if (q >= s.Length || s[q] != '>') return false;
                url = Unescape(s[(p + 1)..q]);
                p = q + 1;
            }
            else
            {
                int q = p, paren = 0;
                while (q < s.Length)
                {
                    char c = s[q];
                    if (c == '\\' && q + 1 < s.Length) { q += 2; continue; }
                    if (char.IsWhiteSpace(c) || char.IsControl(c)) break;
                    if (c == '(') paren++;
                    else if (c == ')') { if (paren == 0) break; paren--; }
                    q++;
                }
                if (paren != 0) return false;
                url = Unescape(s[p..q]);
                p = q;
            }
            while (p < s.Length && (s[p] == ' ' || s[p] == '\n')) p++;
            if (p < s.Length && (s[p] == '"' || s[p] == '\'' || s[p] == '('))
            {
                char open = s[p], closeCh = open == '(' ? ')' : open;
                int q = p + 1;
                while (q < s.Length && s[q] != closeCh) { if (s[q] == '\\') q++; q++; }
                if (q >= s.Length) return false;
                p = q + 1;
                while (p < s.Length && (s[p] == ' ' || s[p] == '\n')) p++;
            }
            if (p >= s.Length || s[p] != ')') return false;
            end = p + 1;
            return true;
        }

        /// <summary>주소에 공백이 들어 있는 `![그림](내 그림.png)` 처럼 규칙에서 벗어난 글도 읽어 준다.</summary>
        private static bool TryLenientDest(string s, int p, out string url, out int end)
        {
            url = "";
            end = p;
            int q = p, paren = 0;
            while (q < s.Length)
            {
                char c = s[q];
                if (c == '\n' || c == '"' || c == '<' || c == '>') return false;
                if (c == '(') paren++;
                else if (c == ')') { if (paren == 0) break; paren--; }
                q++;
            }
            if (q >= s.Length) return false;
            string raw = s[p..q].Trim();
            if (raw.Length == 0) return false;
            url = Unescape(raw);
            end = q + 1;
            return true;
        }

        private bool TryAngle(string s, int i, bool inLink, out MdInline? node, out int end)
        {
            node = null;
            end = i;
            if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0)
            {
                int e = s.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (e < 0) return false;
                end = e + 3;
                return true;
            }
            var am = AutoLinkRx.Match(s, i);
            if (am.Success)
            {
                end = i + am.Length;
                string u = am.Groups[1].Value;
                node = inLink ? new MdText(u) : new MdLink([new MdText(u)], u, PageLink.IsOpenableUri(u));
                return true;
            }
            var mm = EmailRx.Match(s, i);
            if (mm.Success)
            {
                end = i + mm.Length;
                string mail = mm.Groups[1].Value;
                node = inLink ? new MdText(mail) : new MdLink([new MdText(mail)], "mailto:" + mail, true);
                return true;
            }
            var tm = TagRx.Match(s, i);
            if (tm.Success)
            {
                end = i + tm.Length;
                string name = tm.Groups[2].Value.ToLowerInvariant();
                bool closing = tm.Groups[1].Length > 0;
                if (name == "br" && !closing) node = new MdLineBreak();
                else if (name == "img" && !closing)
                {
                    var src = SrcRx.Match(tm.Groups[3].Value);
                    if (src.Success)
                    {
                        var alt = AltRx.Match(tm.Groups[3].Value);
                        string altText = alt.Success ? (alt.Groups[1].Success ? alt.Groups[1].Value : alt.Groups[2].Value) : "";
                        node = new MdImage(WebUtility.HtmlDecode(altText), WebUtility.HtmlDecode(src.Groups[1].Success ? src.Groups[1].Value : src.Groups[2].Value));
                    }
                }
                return true;   // 그 밖의 HTML 태그는 보여 주지 않는다.
            }
            return false;
        }

        private static bool TryBareUrl(string s, int i, out MdInline node, out int end)
        {
            node = null!;
            end = i;
            if (string.Compare(s, i, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) != 0
                && string.Compare(s, i, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) != 0) return false;
            int q = i;
            while (q < s.Length && !char.IsWhiteSpace(s[q]) && s[q] != '<') q++;
            while (q > i && ".,;:!?'\"*_~".Contains(s[q - 1])) q--;
            while (q > i && s[q - 1] == ')' && s[i..q].Count(ch => ch == ')') > s[i..q].Count(ch => ch == '(')) q--;
            string u = s[i..q];
            if (u.IndexOf("//", StringComparison.Ordinal) < 0 || u.Length <= u.IndexOf("//", StringComparison.Ordinal) + 2) return false;
            node = new MdLink([new MdText(u)], u, PageLink.IsOpenableUri(u));
            end = q;
            return true;
        }
    }
}
