using System.Text.Json;
using System.Text.Json.Serialization;

namespace DdoddoPDF.Core;

/// <summary>쪽 크기에 대한 비율(0.0-1.0)로 적은 점. <see cref="NormRect"/> 와 같은 좌표(회전 보기 전, 왼쪽 위 기준).</summary>
public readonly record struct NormPoint(double X, double Y);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InkKind { Pen, Highlighter }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TextEditKind { Replace, Add }

/// <summary>손글씨 획 하나. Width 는 포인트(1/72 인치), Color 는 "#RRGGBB".</summary>
public sealed record InkStroke(string Id, int Page, InkKind Kind, string Color, double Width, double Opacity,
    [property: JsonConverter(typeof(NormPointListConverter))] IReadOnlyList<NormPoint> Points)
{
    public const double MinWidth = 0.25, MaxWidth = 48;

    public static InkStroke Create(int page, InkKind kind, string color, double width, IEnumerable<NormPoint> points)
        => new(Guid.NewGuid().ToString("N"), page, kind, color, width, kind == InkKind.Highlighter ? MarkStyle.HighlighterOpacity : 1.0, points.ToArray());

    /// <summary>쪽 좌표(포인트)의 점이 획에서 tolerance 안에 있는가. 지우개에 쓴다.</summary>
    public bool Hit(double x, double y, double pageWidth, double pageHeight, double tolerance)
    {
        if (Points.Count == 0) return false;
        double reach = Width / 2 + tolerance;
        double ax = Points[0].X * pageWidth, ay = Points[0].Y * pageHeight;
        if (Points.Count == 1) return Distance2(x, y, ax, ay, ax, ay) <= reach * reach;
        for (int i = 1; i < Points.Count; i++)
        {
            double bx = Points[i].X * pageWidth, by = Points[i].Y * pageHeight;
            if (Distance2(x, y, ax, ay, bx, by) <= reach * reach) return true;
            ax = bx; ay = by;
        }
        return false;
    }

    private static double Distance2(double px, double py, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len, 0, 1);
        double ex = px - (ax + t * dx), ey = py - (ay + t * dy);
        return ex * ex + ey * ey;
    }
}

/// <summary>
/// 문구 고치기(<see cref="TextEditKind.Replace"/>: 네모를 바탕색으로 덮고 새 글) 또는 글 덧쓰기(<see cref="TextEditKind.Add"/>: 바탕 없이 글).
/// FontSize 는 포인트. 덮인 원래 글자는 저장한 파일 안에 남는다(보이지만 않는다).
/// </summary>
public sealed record TextOverlayEdit(string Id, int Page, TextEditKind Kind, NormRect Box, string Text, double FontSize, string Color, string? Background)
{
    public const int MaxTextLength = 2000;
    public const double MinFontSize = 4, MaxFontSize = 144;

    public static TextOverlayEdit Create(int page, TextEditKind kind, NormRect box, string text, double fontSize, string color, string? background)
        => new(Guid.NewGuid().ToString("N"), page, kind, box, text, fontSize, color, background);
}

/// <summary>글 상자 배치 규칙. 화면 미리보기와 PDF 저장이 같은 값을 써야 자리가 어긋나지 않는다.</summary>
public static class TextEditLayout
{
    public const double LineHeight = 1.35;   // 글꼴 크기의 배수
    public const double Baseline = 1.05;     // 줄 위에서 글자 밑선까지

    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
}

/// <summary>펜·형광펜·글 색과 투명도.</summary>
public static class MarkStyle
{
    public const string Black = "#000000", Red = "#E53935", Blue = "#1E66D0", Green = "#2E9E44", Yellow = "#FFC400", White = "#FFFFFF";
    public const double HighlighterOpacity = 0.4;
    /// <summary>글자 형광펜의 투명도(0-255).</summary>
    public const byte TextHighlightAlpha = 0x70;

    public static readonly IReadOnlyList<(string Name, string Color)> Presets =
        [("검정", Black), ("빨강", Red), ("파랑", Blue), ("초록", Green), ("노랑", Yellow)];

    public static (byte R, byte G, byte B) TextHighlightRgb(HighlightColor c) => c switch
    {
        HighlightColor.Green => (0x5C, 0xD6, 0x5C),
        HighlightColor.Pink => (0xFF, 0x6F, 0xB5),
        _ => (0xFF, 0xEB, 0x3B),
    };

    public static bool TryParseColor(string? text, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        if (text is not { Length: 7 } || text[0] != '#') return false;
        for (int i = 1; i < 7; i++) if (!char.IsAsciiHexDigit(text[i])) return false;
        var bytes = Convert.FromHexString(text.AsSpan(1));
        rgb = (bytes[0], bytes[1], bytes[2]);
        return true;
    }

    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
}

/// <summary>PDF 한 개에 덧붙인 것 전부: 글자 형광펜, 손글씨 획, 문구 고치기·덧쓰기.</summary>
public sealed record PageMarks(
    IReadOnlyList<PdfAnnotation> Annotations,
    IReadOnlyList<InkStroke> Ink,
    IReadOnlyList<TextOverlayEdit> Texts)
{
    public static readonly PageMarks Empty = new([], [], []);

    public bool IsEmpty => Annotations.Count == 0 && Ink.Count == 0 && Texts.Count == 0;
    /// <summary>파일에 구워 넣을 손글씨·문구 편집이 있다.</summary>
    public bool HasEdits => Ink.Count > 0 || Texts.Count > 0;
}

/// <summary>점 목록을 [x1, y1, x2, y2, …] 로 짧게 적는다.</summary>
public sealed class NormPointListConverter : JsonConverter<IReadOnlyList<NormPoint>>
{
    public override IReadOnlyList<NormPoint> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("점 목록은 배열이어야 합니다.");
        var list = new List<NormPoint>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            double x = reader.GetDouble();
            if (!reader.Read() || reader.TokenType == JsonTokenType.EndArray) throw new JsonException("점의 좌표가 짝이 맞지 않습니다.");
            list.Add(new NormPoint(x, reader.GetDouble()));
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<NormPoint> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var p in value)
        {
            writer.WriteNumberValue(Math.Round(p.X, 5));
            writer.WriteNumberValue(Math.Round(p.Y, 5));
        }
        writer.WriteEndArray();
    }
}
