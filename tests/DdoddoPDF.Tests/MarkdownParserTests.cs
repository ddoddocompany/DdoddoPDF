using System.Text;
using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class MarkdownParserTests
{
    private static IReadOnlyList<MdBlock> Blocks(string md) => MarkdownParser.Parse(md).Blocks;

    private static string Text(MdBlock b) => b switch
    {
        MdParagraph p => MarkdownParser.PlainText(p.Inlines),
        MdHeading h => MarkdownParser.PlainText(h.Inlines),
        _ => throw new InvalidOperationException(b.GetType().Name),
    };

    private static IReadOnlyList<MdInline> Inlines(string md) => Assert.IsType<MdParagraph>(Assert.Single(Blocks(md))).Inlines;

    // ---------- 제목·문단 ----------

    [Fact]
    public void Headings_Level1To6()
    {
        var blocks = Blocks("# 하나\n## 둘\n### 셋\n#### 넷\n##### 다섯\n###### 여섯");
        Assert.Equal(6, blocks.Count);
        for (int i = 0; i < 6; i++)
        {
            var h = Assert.IsType<MdHeading>(blocks[i]);
            Assert.Equal(i + 1, h.Level);
        }
        Assert.Equal("하나", Text(blocks[0]));
        Assert.Equal("여섯", Text(blocks[5]));
    }

    [Fact]
    public void Heading_ClosingHashesAndHashtagText()
    {
        Assert.Equal("제목", Text(Assert.Single(Blocks("## 제목 ##"))));
        // 공백이 없는 #은 제목이 아니다.
        Assert.IsType<MdParagraph>(Assert.Single(Blocks("#해시태그")));
        // 7개 이상은 제목이 아니다.
        Assert.IsType<MdParagraph>(Assert.Single(Blocks("####### 일곱")));
    }

    [Fact]
    public void SetextHeadings()
    {
        var h1 = Assert.IsType<MdHeading>(Assert.Single(Blocks("큰 제목\n=====")));
        var h2 = Assert.IsType<MdHeading>(Assert.Single(Blocks("작은 제목\n-----")));
        Assert.Equal(1, h1.Level);
        Assert.Equal(2, h2.Level);
    }

    [Fact]
    public void Paragraphs_SplitByBlankLine_SoftAndHardBreaks()
    {
        var blocks = Blocks("첫째 줄\n둘째 줄\n\n새 문단");
        Assert.Equal(2, blocks.Count);
        Assert.Equal("첫째 줄 둘째 줄", Text(blocks[0]));

        var hard = Inlines("가나  \n다라");
        Assert.Contains(hard, n => n is MdLineBreak);
        var hard2 = Inlines("가나\\\n다라");
        Assert.Contains(hard2, n => n is MdLineBreak);
        Assert.Contains(Inlines("가나<br>다라"), n => n is MdLineBreak);
    }

    // ---------- 글자 모양 ----------

    [Fact]
    public void Inline_BoldItalicStrikeCode()
    {
        var inl = Inlines("**굵게** *기울임* ~~취소~~ `코드`");
        Assert.Contains(inl, n => n is MdStrong s && MarkdownParser.PlainText(s.Children) == "굵게");
        Assert.Contains(inl, n => n is MdEmphasis e && MarkdownParser.PlainText(e.Children) == "기울임");
        Assert.Contains(inl, n => n is MdStrike k && MarkdownParser.PlainText(k.Children) == "취소");
        Assert.Contains(inl, n => n is MdCode c && c.Text == "코드");
    }

    [Fact]
    public void Inline_KoreanBoldFollowedByParticle()
    {
        var inl = Inlines("**굵은 글씨**입니다");
        var strong = Assert.IsType<MdStrong>(inl[0]);
        Assert.Equal("굵은 글씨", MarkdownParser.PlainText(strong.Children));
        Assert.Equal("입니다", MarkdownParser.PlainText(inl.Skip(1)));
    }

    [Fact]
    public void Inline_TripleStarsNestBoldAndItalic()
    {
        var inl = Inlines("***둘 다***");
        var outer = Assert.Single(inl);
        Assert.True(outer is MdEmphasis or MdStrong);
        Assert.Equal("둘 다", MarkdownParser.PlainText(inl));
    }

    [Fact]
    public void Inline_SnakeCaseUnderscoresStayText()
    {
        var inl = Inlines("file_name_here 입니다");
        Assert.All(inl, n => Assert.IsType<MdText>(n));
        Assert.Equal("file_name_here 입니다", MarkdownParser.PlainText(inl));
    }

    [Fact]
    public void Inline_CodeSpanKeepsMarkdownCharsAndEscapesWork()
    {
        var inl = Inlines(@"`**굵게 아님**` 그리고 \*별\*");
        Assert.Equal("**굵게 아님**", Assert.IsType<MdCode>(inl[0]).Text);
        Assert.Equal(" 그리고 *별*", MarkdownParser.PlainText(inl.Skip(1)));
    }

    [Fact]
    public void Inline_EntitiesAndHtmlComments()
    {
        Assert.Equal("A & B < C", MarkdownParser.PlainText(Inlines("A &amp; B &lt; C")));
        Assert.Equal("앞뒤", MarkdownParser.PlainText(Inlines("앞<!-- 숨김 -->뒤")));
        Assert.Empty(Blocks("<!--\n여러 줄 주석\n-->"));
    }

    // ---------- 목록 ----------

    [Fact]
    public void List_BulletAndOrdered()
    {
        var bullet = Assert.IsType<MdList>(Assert.Single(Blocks("- 사과\n- 배\n- 감")));
        Assert.False(bullet.Ordered);
        Assert.Equal(3, bullet.Items.Count);

        var ordered = Assert.IsType<MdList>(Assert.Single(Blocks("3. 셋\n4. 넷")));
        Assert.True(ordered.Ordered);
        Assert.Equal(3, ordered.Start);
        Assert.Equal(2, ordered.Items.Count);
    }

    [Fact]
    public void List_NestedAndTaskItems()
    {
        var list = Assert.IsType<MdList>(Assert.Single(Blocks("- 위\n  - 아래 하나\n  - 아래 둘\n- 다음")));
        Assert.Equal(2, list.Items.Count);
        Assert.Contains(list.Items[0].Blocks, b => b is MdList { Items.Count: 2 });

        var tasks = Assert.IsType<MdList>(Assert.Single(Blocks("- [x] 끝냄\n- [ ] 할 일")));
        Assert.True(tasks.Items[0].Checked);
        Assert.False(tasks.Items[1].Checked);
        Assert.Equal("끝냄", Text(tasks.Items[0].Blocks[0]));
    }

    [Fact]
    public void List_DifferentMarkersMakeSeparateLists()
    {
        var blocks = Blocks("- 가\n- 나\n\n1. 하나\n2. 둘");
        Assert.Equal(2, blocks.Count);
        Assert.False(((MdList)blocks[0]).Ordered);
        Assert.True(((MdList)blocks[1]).Ordered);
    }

    // ---------- 인용·가로선·코드 ----------

    [Fact]
    public void Quote_ContainsBlocksAndLazyLines()
    {
        var q = Assert.IsType<MdQuote>(Assert.Single(Blocks("> 인용 첫줄\n이어지는 줄\n> - 목록")));
        Assert.Equal(2, q.Blocks.Count);
        Assert.IsType<MdParagraph>(q.Blocks[0]);
        Assert.IsType<MdList>(q.Blocks[1]);
    }

    [Fact]
    public void HorizontalRules()
    {
        Assert.Equal(3, Blocks("위\n\n---\n\n***\n\n___").Count(b => b is MdRule));
        Assert.All(Blocks("---\n***\n___\n- - -"), b => Assert.IsType<MdRule>(b));
    }

    [Fact]
    public void FencedCodeBlock_KeepsContentAndLanguage()
    {
        var code = Assert.IsType<MdCodeBlock>(Assert.Single(Blocks("```csharp\nvar a = **1**;\n# 제목 아님\n```")));
        Assert.Equal("csharp", code.Language);
        Assert.Equal("var a = **1**;\n# 제목 아님", code.Text);
    }

    [Fact]
    public void FencedCodeBlock_TildeAndUnclosedAndEmpty()
    {
        var tilde = Assert.IsType<MdCodeBlock>(Assert.Single(Blocks("~~~\n가\n~~~")));
        Assert.Equal("가", tilde.Text);

        var open = Blocks("앞\n\n```\n닫히지 않음\n끝까지");
        Assert.Equal(2, open.Count);
        Assert.Equal("닫히지 않음\n끝까지", Assert.IsType<MdCodeBlock>(open[1]).Text);

        Assert.Equal("", Assert.IsType<MdCodeBlock>(Assert.Single(Blocks("```\n```"))).Text);
    }

    [Fact]
    public void IndentedCodeBlock()
    {
        var code = Assert.IsType<MdCodeBlock>(Assert.Single(Blocks("    int a;\n    int b;")));
        Assert.Equal("int a;\nint b;", code.Text);
    }

    // ---------- 표 ----------

    [Fact]
    public void Table_HeaderAlignmentRowsAndPadding()
    {
        var t = Assert.IsType<MdTable>(Assert.Single(Blocks(
            "| 이름 | 수량 | 비고 |\n|:--|--:|:-:|\n| 사과 | 3 | 신선 |\n| 배 | 5 |\n| 감 | 1 | a \\| b | 넘침 |")));
        Assert.Equal(3, t.Header.Count);
        Assert.Equal("이름", MarkdownParser.PlainText(t.Header[0]));
        Assert.Equal([MdAlign.Left, MdAlign.Right, MdAlign.Center], t.Aligns);
        Assert.Equal(3, t.Rows.Count);
        Assert.All(t.Rows, r => Assert.Equal(3, r.Count));
        Assert.Equal("", MarkdownParser.PlainText(t.Rows[1][2]));            // 모자란 칸은 빈 칸
        Assert.Equal("a | b", MarkdownParser.PlainText(t.Rows[2][2]));       // 이스케이프한 파이프
    }

    [Fact]
    public void Table_WithoutOuterPipes_AndInlineMarkup()
    {
        var t = Assert.IsType<MdTable>(Assert.Single(Blocks("가 | 나\n--|--\n**굵게** | `코드`")));
        Assert.Equal(2, t.Header.Count);
        Assert.IsType<MdStrong>(t.Rows[0][0][0]);
        Assert.IsType<MdCode>(t.Rows[0][1][0]);
    }

    [Fact]
    public void Table_NotATable_WhenColumnCountsDiffer()
    {
        var blocks = Blocks("가 | 나\n---");
        Assert.DoesNotContain(blocks, b => b is MdTable);
    }

    // ---------- 링크 보안 ----------

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("https://example.com/a?b=1#c")]
    [InlineData("mailto:a@example.com")]
    [InlineData("HTTPS://EXAMPLE.COM")]
    public void Link_AllowedSchemesAreSafe(string url)
    {
        var link = Assert.IsType<MdLink>(Inlines($"[열기]({url})")[0]);
        Assert.True(link.IsSafe);
        Assert.Equal(url, link.Url);
        Assert.Equal("열기", MarkdownParser.PlainText(link.Children));
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/a")]
    [InlineData("data:text/html;base64,AAAA")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("C:\\Windows\\notepad.exe")]
    [InlineData("\\\\server\\share\\a.exe")]
    [InlineData("./other.md")]
    [InlineData("#section")]
    [InlineData("www.example.com")]
    [InlineData("//example.com")]
    public void Link_OtherTargetsAreBlocked(string url)
    {
        var inl = Inlines($"[눌러](<{url}>)");
        var link = Assert.IsType<MdLink>(inl[0]);
        Assert.False(link.IsSafe);
    }

    [Fact]
    public void Link_TitleAngleBracketsAndParenthesesInUrl()
    {
        var a = Assert.IsType<MdLink>(Inlines("[x](https://a.com/b_(c) \"제목\")")[0]);
        Assert.Equal("https://a.com/b_(c)", a.Url);
        Assert.True(a.IsSafe);
        var b = Assert.IsType<MdLink>(Inlines("[x](<https://a.com/b c>)")[0]);
        Assert.Equal("https://a.com/b c", b.Url);
    }

    [Fact]
    public void Link_AutolinkBareUrlAndReference()
    {
        Assert.True(Assert.IsType<MdLink>(Inlines("<https://example.com>")[0]).IsSafe);
        Assert.False(Assert.IsType<MdLink>(Inlines("<file:///C:/a.txt>")[0]).IsSafe);

        var bare = Inlines("주소는 https://example.com/path). 입니다");
        var link = Assert.IsType<MdLink>(bare[1]);
        Assert.Equal("https://example.com/path", link.Url);
        Assert.Equal("). 입니다", MarkdownParser.PlainText(bare.Skip(2)));

        var blocks = Blocks("[문서][a] 와 [다른][]\n\n[a]: https://example.com/a\n[다른]: javascript:alert(1)");
        var para = Assert.IsType<MdParagraph>(Assert.Single(blocks));
        Assert.True(para.Inlines.OfType<MdLink>().First().IsSafe);
        Assert.False(para.Inlines.OfType<MdLink>().Last().IsSafe);
    }

    [Fact]
    public void Link_InsideCodeBlockOrCodeSpan_IsNotLink()
    {
        Assert.DoesNotContain(Inlines("`[a](https://x.com)`"), n => n is MdLink);
        var code = Assert.IsType<MdCodeBlock>(Assert.Single(Blocks("```\n[a](https://x.com)\n```")));
        Assert.Contains("https://x.com", code.Text);
    }

    // ---------- 그림 ----------

    [Fact]
    public void Image_KeepsAltAndSource()
    {
        var img = Assert.IsType<MdImage>(Inlines("![로고 그림](images/logo.png)")[0]);
        Assert.Equal("로고 그림", img.Alt);
        Assert.Equal("images/logo.png", img.Source);

        var html = Assert.IsType<MdImage>(Inlines("<img src=\"a/b.png\" alt=\"설명\" width=100>")[0]);
        Assert.Equal("a/b.png", html.Source);
        Assert.Equal("설명", html.Alt);

        // 공백이 들어 있는 경로도 읽는다.
        Assert.Equal("내 그림.png", Assert.IsType<MdImage>(Inlines("![x](내 그림.png)")[0]).Source);
    }

    [Fact]
    public void Image_InsideLinkKeepsLink()
    {
        var link = Assert.IsType<MdLink>(Inlines("[![배지](b.png)](https://example.com)")[0]);
        Assert.IsType<MdImage>(Assert.Single(link.Children));
    }

    // ---------- UTF-8 한글 ----------

    [Fact]
    public void Decode_Utf8WithAndWithoutBom()
    {
        const string md = "# 한글 제목\n\n가나다라마바사 😀 ✓";
        var plain = new UTF8Encoding(false).GetBytes(md);
        var bom = new UTF8Encoding(true).GetPreamble().Concat(plain).ToArray();
        Assert.Equal(md, MarkdownFile.Decode(plain));
        Assert.Equal(md, MarkdownFile.Decode(bom));
        Assert.Equal("한글 제목", Text(Blocks(MarkdownFile.Decode(bom))[0]));
    }

    [Fact]
    public void Decode_FallsBackWhenNotUtf8()
    {
        var cp949 = CodePagesEncodingProvider.Instance.GetEncoding(949)!;
        const string md = "# 한글 문서\n본문입니다.";
        var bytes = cp949.GetBytes(md);
        Assert.Equal(md, MarkdownFile.Decode(bytes, cp949));
        // 기본 폴백을 써도 예외 없이 글자를 돌려준다.
        Assert.False(string.IsNullOrEmpty(MarkdownFile.Decode(bytes)));
    }

    [Fact]
    public void Decode_Utf16WithBomAndEmpty()
    {
        const string md = "# 유니코드";
        var le = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(md)).ToArray();
        var be = Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(md)).ToArray();
        Assert.Equal(md, MarkdownFile.Decode(le));
        Assert.Equal(md, MarkdownFile.Decode(be));
        Assert.Equal("", MarkdownFile.Decode([]));
    }

    [Fact]
    public void ReadAllText_ReadsKoreanFileFromDisk()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ddoddo-md-{Guid.NewGuid():N}.md");
        try
        {
            File.WriteAllBytes(path, new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes("# 안녕하세요\n**굵게**")).ToArray());
            var doc = MarkdownParser.Parse(MarkdownFile.ReadAllText(path));
            Assert.Equal("안녕하세요", Text(doc.Blocks[0]));
            Assert.IsType<MdStrong>(Inlines("**굵게**")[0]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void IsMarkdownPath_MatchesExtensions()
    {
        Assert.True(MarkdownFile.IsMarkdownPath(@"C:\a\README.md"));
        Assert.True(MarkdownFile.IsMarkdownPath(@"C:\a\노트.MARKDOWN"));
        Assert.False(MarkdownFile.IsMarkdownPath(@"C:\a\file.pdf"));
        Assert.False(MarkdownFile.IsMarkdownPath(@"C:\a\md"));
        Assert.False(MarkdownFile.IsMarkdownPath(null));
    }

    // ---------- 빈 글·깨진 문법 ----------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t\n  ")]
    [InlineData("\uFEFF")]
    public void EmptyInput_GivesEmptyDocument(string? md)
    {
        Assert.Empty(MarkdownParser.Parse(md).Blocks);
    }

    [Theory]
    [InlineData("**굵게 안 닫힘")]
    [InlineData("*한쪽만")]
    [InlineData("_ _ _ a")]
    [InlineData("~~취소 안 닫힘")]
    [InlineData("`코드 안 닫힘")]
    [InlineData("[링크](")]
    [InlineData("[링크](https://a.com")]
    [InlineData("[링크]")]
    [InlineData("[")]
    [InlineData("![")]
    [InlineData("![alt](")]
    [InlineData("<")]
    [InlineData("<a href=")]
    [InlineData("&")]
    [InlineData("&#99999999;")]
    [InlineData("| 가 | 나 |\n|--|")]
    [InlineData("|||\n|-|-|-|\n|")]
    [InlineData(">")]
    [InlineData(">>>>")]
    [InlineData("-")]
    [InlineData("1.")]
    [InlineData("- \n- \n-")]
    [InlineData("```")]
    [InlineData("#")]
    [InlineData("\\")]
    [InlineData("[ref]: ")]
    [InlineData("a\u0000b")]
    public void BrokenSyntax_DoesNotThrow(string md)
    {
        var doc = MarkdownParser.Parse(md);
        Assert.NotNull(doc);
    }

    [Fact]
    public void BrokenSyntax_UnclosedMarkersStayAsText()
    {
        Assert.Equal("**굵게 안 닫힘", MarkdownParser.PlainText(Inlines("**굵게 안 닫힘")));
        Assert.Equal("[링크](https://a.com", MarkdownParser.PlainText(Inlines("[링크](https://a.com")));
        Assert.Equal("`코드", MarkdownParser.PlainText(Inlines("`코드")));
    }

    [Fact]
    public void DeepNesting_DoesNotOverflowStack()
    {
        string quotes = new string('>', 5000) + " 깊은 인용";
        Assert.NotNull(MarkdownParser.Parse(quotes));

        string lists = string.Concat(Enumerable.Range(0, 400).Select(i => new string(' ', i * 2) + "- 항목\n"));
        Assert.NotNull(MarkdownParser.Parse(lists));

        string brackets = new string('[', 3000) + "x" + new string(']', 3000) + "(https://a.com)";
        Assert.NotNull(MarkdownParser.Parse(brackets));

        string stars = string.Concat(Enumerable.Repeat("*a ", 3000)) + string.Concat(Enumerable.Repeat("b* ", 3000));
        Assert.NotNull(MarkdownParser.Parse(stars));
    }

    [Fact]
    public void RandomGarbage_NeverThrows()
    {
        var rnd = new Random(1234);
        const string alphabet = "#*_~`[]()<>!|-+=:.\\&\n \t가나다1a\"'x/";
        for (int n = 0; n < 300; n++)
        {
            var sb = new StringBuilder();
            int len = rnd.Next(0, 200);
            for (int k = 0; k < len; k++) sb.Append(alphabet[rnd.Next(alphabet.Length)]);
            var doc = MarkdownParser.Parse(sb.ToString());
            Assert.NotNull(doc);
        }
    }

    [Fact]
    public void MixedDocument_ParsesInOrder()
    {
        const string md = """
            # 제목

            소개 문장입니다. **중요**하고 [링크](https://example.com)가 있어요.

            - 하나
            - 둘

            > 인용

            ```
            code
            ```

            | a | b |
            |---|---|
            | 1 | 2 |

            ---
            """;
        var blocks = Blocks(md);
        Assert.Collection(blocks,
            b => Assert.IsType<MdHeading>(b),
            b => Assert.IsType<MdParagraph>(b),
            b => Assert.IsType<MdList>(b),
            b => Assert.IsType<MdQuote>(b),
            b => Assert.IsType<MdCodeBlock>(b),
            b => Assert.IsType<MdTable>(b),
            b => Assert.IsType<MdRule>(b));
    }
}
