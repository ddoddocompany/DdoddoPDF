using System.Text;

namespace DdoddoPDF.Tests;

/// <summary>시험용 PDF 를 코드로 직접 만든다(저작권 있는 파일을 쓰지 않는다).</summary>
internal static class SamplePdf
{
    /// <summary>쪽마다 지정한 크기의 빈 쪽 + 글자 한 줄이 있는 PDF 바이트.</summary>
    public static byte[] Create(params (int W, int H)[] pages) => Build([], pages);

    /// <summary>목차 항목. Page 는 0부터, -1 이면 이동할 곳이 없는 항목.</summary>
    public sealed record Mark(string Title, int Page, params Mark[] Children);

    public static byte[] CreateWithOutline(Mark[] outline, params (int W, int H)[] pages) => Build(outline, pages);

    /// <summary>쪽 위 링크. 사각형은 PDF 좌표(왼쪽 아래 기준). Dest 가 있으면 문서 안 이동(0부터), 아니면 Uri.</summary>
    public sealed record Link(int Page, int X1, int Y1, int X2, int Y2, int Dest = -1, string? Uri = null);

    public static byte[] CreateWithLinks(Link[] links, params (int W, int H)[] pages) => Build([], pages, links);

    private static byte[] Build(Mark[] outline, (int W, int H)[] pages, Link[]? links = null)
    {
        links ??= [];
        var objs = new List<string>();
        int n = pages.Length;
        // 1: Catalog, 2: Pages, 3: Font, 이후 쪽마다 (Page, Contents)
        objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objs.Add($"<< /Type /Pages /Count {n} /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(i => $"{4 + i * 2} 0 R"))}] >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int i = 0; i < n; i++)
        {
            var (w, h) = pages[i];
            string content = $"BT /F1 24 Tf 40 {h - 60} Td (Page {i + 1}) Tj ET";
            // 링크 주석 번호: 쪽 객체들 바로 뒤에서 차례로
            var annots = links.Select((l, k) => (l, id: 4 + n * 2 + k)).Where(x => x.l.Page == i).Select(x => $"{x.id} 0 R").ToList();
            string annotText = annots.Count > 0 ? $" /Annots [{string.Join(" ", annots)}]" : "";
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Contents {5 + i * 2} 0 R /Resources << /Font << /F1 3 0 R >> >>{annotText} >>");
            objs.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        foreach (var l in links)
        {
            string target = l.Dest >= 0 ? $"/Dest [{4 + l.Dest * 2} 0 R /Fit]" : $"/A << /S /URI /URI ({l.Uri}) >>";
            objs.Add($"<< /Type /Annot /Subtype /Link /Rect [{l.X1} {l.Y1} {l.X2} {l.Y2}] /Border [0 0 0] {target} >>");
        }

        if (outline.Length > 0)
        {
            int root = objs.Count + 1;
            objs.Add("");
            var (first, last) = AddMarks(objs, outline, root);
            objs[root - 1] = $"<< /Type /Outlines /First {first} 0 R /Last {last} 0 R >>";
            objs[0] = $"<< /Type /Catalog /Pages 2 0 R /Outlines {root} 0 R >>";
        }

        return Write(objs);
    }

    /// <summary>
    /// 쪽마다 글자 한 줄(한글 가능)이 있는 400x400 PDF. 글꼴을 담지 않고 ToUnicode 표로 글자를 알려 준다.
    /// 글자 하나의 너비는 20, 줄의 기준선은 아래에서 300.
    /// </summary>
    public static byte[] CreateText(params string[] pages)
    {
        var chars = pages.SelectMany(p => p).Distinct().ToList();
        int n = pages.Length;
        var objs = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {n} /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(i => $"{7 + i * 2} 0 R"))}] >>",
            "<< /Type /Font /Subtype /Type0 /BaseFont /Sample /Encoding /Identity-H /DescendantFonts [4 0 R] /ToUnicode 6 0 R >>",
            "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Sample /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor 5 0 R /DW 1000 >>",
            "<< /Type /FontDescriptor /FontName /Sample /Flags 4 /FontBBox [0 -120 1000 880] /ItalicAngle 0 /Ascent 880 /Descent -120 /CapHeight 880 /StemV 80 >>",
        };
        string map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Adobe-Identity-UCS def /CMapType 2 def\n"
            + "1 begincodespacerange <0000> <FFFF> endcodespacerange\n"
            + $"{chars.Count} beginbfchar\n" + string.Concat(chars.Select((c, i) => $"<{i + 1:X4}> <{(int)c:X4}>\n"))
            + "endbfchar endcmap CMapName currentdict /CMap defineresource pop end end";
        objs.Add($"<< /Length {map.Length} >>\nstream\n{map}\nendstream");
        for (int i = 0; i < n; i++)
        {
            string codes = string.Concat(pages[i].Select(c => (chars.IndexOf(c) + 1).ToString("X4")));
            string content = $"BT /F1 20 Tf 40 300 Td <{codes}> Tj ET";
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 400] /Contents {8 + i * 2} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objs.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        return Write(objs);
    }

    private static byte[] Write(List<string> objs)
    {
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(sb.Length);
            sb.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n");
        }
        int xref = sb.Length;
        sb.Append($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static (int First, int Last) AddMarks(List<string> objs, Mark[] marks, int parent)
    {
        int[] ids = new int[marks.Length];
        for (int i = 0; i < marks.Length; i++) { objs.Add(""); ids[i] = objs.Count; }
        for (int i = 0; i < marks.Length; i++)
        {
            var m = marks[i];
            string title = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(m.Title)) + ">";
            var d = new StringBuilder($"<< /Title {title} /Parent {parent} 0 R");
            if (i > 0) d.Append($" /Prev {ids[i - 1]} 0 R");
            if (i < marks.Length - 1) d.Append($" /Next {ids[i + 1]} 0 R");
            if (m.Page >= 0) d.Append($" /Dest [{4 + m.Page * 2} 0 R /Fit]");
            if (m.Children.Length > 0)
            {
                var (first, last) = AddMarks(objs, m.Children, ids[i]);
                d.Append($" /First {first} 0 R /Last {last} 0 R /Count {m.Children.Length}");
            }
            objs[ids[i] - 1] = d.Append(" >>").ToString();
        }
        return (ids[0], ids[^1]);
    }

    public static string WriteTemp(byte[] data, string name = "샘플 문서.pdf")
    {
        string dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);   // 한글·공백 경로 시험
        File.WriteAllBytes(path, data);
        return path;
    }
}
