"""Writes the sample PDF (Korean text + outline) used for docs/screenshot.png.

    python tools/make-sample-pdf.py <out.pdf>
    dotnet run --project src/DdoddoPDF.App -- --capture-screenshot docs/screenshot.png <out.pdf>

Standard library only. It embeds the Windows Malgun Gothic fonts, so keep the output out of the repository.
"""
import os
import struct
import sys


class Font:
    """Just enough of a TrueType reader: character to glyph, and glyph widths."""

    def __init__(self, path):
        with open(path, "rb") as f:
            self.data = d = f.read()
        tables = {}
        for i in range(struct.unpack_from(">H", d, 4)[0]):
            tag, _, offset, _ = struct.unpack_from(">4sIII", d, 12 + 16 * i)
            tables[tag] = offset
        self.units = struct.unpack_from(">H", d, tables[b"head"] + 18)[0]
        count = struct.unpack_from(">H", d, tables[b"hhea"] + 34)[0]
        self.advances = [struct.unpack_from(">H", d, tables[b"hmtx"] + 4 * i)[0] for i in range(count)]
        self.cmap = self._format4(tables[b"cmap"])
        self.used = {}

    def _format4(self, base):
        d = self.data
        for i in range(struct.unpack_from(">H", d, base + 2)[0]):
            platform, encoding, offset = struct.unpack_from(">HHI", d, base + 4 + 8 * i)
            if platform == 3 and encoding == 1 and struct.unpack_from(">H", d, base + offset)[0] == 4:
                break
        else:
            raise ValueError("no Unicode BMP cmap")
        t = base + offset
        segs = struct.unpack_from(">H", d, t + 6)[0] // 2
        ends = struct.unpack_from(f">{segs}H", d, t + 14)
        starts = struct.unpack_from(f">{segs}H", d, t + 16 + 2 * segs)
        deltas = struct.unpack_from(f">{segs}H", d, t + 16 + 4 * segs)
        range_at = t + 16 + 6 * segs
        ranges = struct.unpack_from(f">{segs}H", d, range_at)
        result = {}
        for i in range(segs):
            for c in range(starts[i], min(ends[i], 0xFFFE) + 1):
                if ranges[i] == 0:
                    g = (c + deltas[i]) & 0xFFFF
                else:
                    g = struct.unpack_from(">H", d, range_at + 2 * i + ranges[i] + 2 * (c - starts[i]))[0]
                    if g:
                        g = (g + deltas[i]) & 0xFFFF
                if g:
                    result[c] = g
        return result

    def encode(self, text):
        glyphs = [self.cmap.get(ord(ch), 0) for ch in text]
        self.used.update(zip(glyphs, (ord(ch) for ch in text)))
        return "".join(f"{g:04X}" for g in glyphs)

    def width(self, glyph):
        return round(self.advances[min(glyph, len(self.advances) - 1)] * 1000 / self.units)


CHAPTERS = [  # (chapter title, [(heading, sentences)])
    ("1. 처음 시작하기", [
        ("문서 여는 방법", [
            "열기 단추를 누르거나 파일을 창에 끌어다 놓으면 문서가 열립니다.",
            "PDF 문서뿐 아니라 마크다운 문서도 같은 창에서 볼 수 있습니다.",
            "암호가 걸린 PDF 는 암호를 넣으면 열립니다.",
            "닫았던 문서는 최근 파일 목록에서 다시 열 수 있습니다.",
        ]),
        ("탭으로 여러 문서 보기", [
            "문서를 더 열면 위쪽에 탭이 하나씩 늘어납니다.",
            "Ctrl+Tab 을 누르면 다음 탭으로, Ctrl+W 를 누르면 탭이 닫힙니다.",
            "같은 파일을 다시 열면 이미 열려 있는 탭으로 이동합니다.",
            "탭마다 보던 쪽과 확대 비율이 그대로 남습니다.",
        ]),
    ]),
    ("2. 화면 보기와 확대 비율 조절", [
        ("너비 맞춤과 쪽 맞춤", [
            "도구 막대의 확대 비율 칸에서 원하는 크기를 고르거나 직접 입력합니다.",
            "Ctrl 키를 누른 채 마우스 휠을 굴려도 확대와 축소가 됩니다.",
            "가로로 긴 쪽은 90도 회전해서 볼 수 있고 원본 파일은 그대로입니다.",
        ]),
        ("전체 화면과 발표 모드에서 한 쪽씩 크게 보기", [
            "F11 을 누르면 문서만 화면 가득 보입니다.",
            "F5 를 누르면 한 쪽씩 화면에 맞춰 보여 줍니다.",
            "Esc 를 누르면 원래 화면으로 돌아옵니다.",
        ]),
    ]),
    ("3. 찾기, 형광펜, 메모", [
        ("문서 안에서 낱말 찾기", [
            "Ctrl+F 를 누르고 낱말을 넣으면 일치하는 곳이 표시됩니다.",
            "F3 으로 다음 결과, Shift+F3 으로 이전 결과를 봅니다.",
        ]),
        ("형광펜을 칠하고 짧은 메모 남기기", [
            "글자를 끌어서 고른 뒤 Ctrl+H 를 누르면 형광펜이 칠해집니다.",
            "형광펜과 메모는 PDF 파일을 고치지 않고 내 컴퓨터에 따로 저장됩니다.",
            "같은 문서를 다시 열면 칠한 자리가 그대로 나타납니다.",
        ]),
    ]),
]


def build():
    fonts_dir = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts")
    fonts = {"F1": Font(os.path.join(fonts_dir, "malgun.ttf")), "F2": Font(os.path.join(fonts_dir, "malgunbd.ttf"))}

    def line(name, size, x, y, text):
        return f"BT /{name} {size} Tf {x} {y} Td <{fonts[name].encode(text)}> Tj ET\n"

    contents = []
    for title, sections in CHAPTERS:
        s = "0.776 0.157 0.157 rg 56 790 40 6 re f 0.12 0.14 0.16 rg\n" + line("F2", 24, 56, 748, title)
        y = 700
        for head, body in sections:
            s += line("F2", 15, 56, y, head)
            y -= 30
            for sentence in body:
                s += line("F1", 12, 56, y, sentence)
                y -= 22
            y -= 26
        contents.append(s.encode("ascii"))

    # Objects: 1 catalog, 2 pages, 3-7 font F1, 8-12 font F2, then page/content pairs, then the outline.
    objects = []

    def add(head, stream=None):
        objects.append((head, stream))

    def stream(data, extra=""):
        add(f"<< /Length {len(data)}{extra} >>", data)

    n = len(CHAPTERS)
    first_page = 13
    root = first_page + 2 * n
    add(f"<< /Type /Catalog /Pages 2 0 R /Outlines {root} 0 R >>")
    add(f"<< /Type /Pages /Count {n} /Kids [{' '.join(f'{first_page + 2 * i} 0 R' for i in range(n))}] >>")
    for name, font in fonts.items():
        base = len(objects) + 1
        keys = sorted(font.used)
        widths = " ".join(f"{g} [{font.width(g)}]" for g in keys)
        cmap = ("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Adobe-Identity-UCS def "
                "/CMapType 2 def\n1 begincodespacerange <0000> <FFFF> endcodespacerange\n")
        for i in range(0, len(keys), 100):
            chunk = keys[i:i + 100]
            cmap += f"{len(chunk)} beginbfchar\n" + "".join(f"<{g:04X}> <{font.used[g]:04X}>\n" for g in chunk) + "endbfchar\n"
        cmap += "endcmap CMapName currentdict /CMap defineresource pop end end"
        add(f"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H "
            f"/DescendantFonts [{base + 1} 0 R] /ToUnicode {base + 4} 0 R >>")
        add(f"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) "
            f"/Ordering (Identity) /Supplement 0 >> /FontDescriptor {base + 2} 0 R /CIDToGIDMap /Identity /W [{widths}] >>")
        add(f"<< /Type /FontDescriptor /FontName /{name} /Flags 4 /FontBBox [0 -250 1000 900] /ItalicAngle 0 "
            f"/Ascent 900 /Descent -250 /CapHeight 700 /StemV 80 /FontFile2 {base + 3} 0 R >>")
        stream(font.data, f" /Length1 {len(font.data)}")
        stream(cmap.encode("ascii"))
    for i in range(n):
        add(f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {first_page + 2 * i + 1} 0 R "
            "/Resources << /Font << /F1 3 0 R /F2 8 0 R >> >> >>")
        stream(contents[i])

    def title_of(text):
        return "<FEFF" + text.encode("utf-16-be").hex().upper() + ">"

    # Outline: each chapter has its headings as children.
    top, following = [], root + 1
    for _, sections in CHAPTERS:
        top.append(following)
        following += 1 + len(sections)
    add(f"<< /Type /Outlines /First {top[0]} 0 R /Last {top[-1]} 0 R >>")

    def siblings(ids, index):
        text = f" /Prev {ids[index - 1]} 0 R" if index > 0 else ""
        return text + (f" /Next {ids[index + 1]} 0 R" if index < len(ids) - 1 else "")

    for i, (title, sections) in enumerate(CHAPTERS):
        heads = [head for head, _ in sections]
        me, page = top[i], first_page + 2 * i
        children = [me + 1 + k for k in range(len(heads))]
        add(f"<< /Title {title_of(title)} /Parent {root} 0 R /Dest [{page} 0 R /Fit] /First {children[0]} 0 R "
            f"/Last {children[-1]} 0 R /Count {len(heads)}{siblings(top, i)} >>")
        for k, head in enumerate(heads):
            add(f"<< /Title {title_of(head)} /Parent {me} 0 R /Dest [{page} 0 R /Fit]{siblings(children, k)} >>")

    out = bytearray(b"%PDF-1.5\n")
    offsets = []
    for number, (head, data) in enumerate(objects, 1):
        offsets.append(len(out))
        out += f"{number} 0 obj\n{head}\n".encode("ascii")
        if data is not None:
            out += b"stream\n" + data + b"\nendstream\n"
        out += b"endobj\n"
    xref = len(out)
    out += f"xref\n0 {len(objects) + 1}\n0000000000 65535 f \n".encode("ascii")
    out += "".join(f"{o:010d} 00000 n \n" for o in offsets).encode("ascii")
    out += f"trailer\n<< /Size {len(objects) + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode("ascii")
    return bytes(out)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("usage: python make-sample-pdf.py <out.pdf>")
    pdf = build()
    with open(sys.argv[1], "wb") as f:
        f.write(pdf)
    print(f"Sample PDF: {sys.argv[1]} ({len(pdf)} bytes)")
