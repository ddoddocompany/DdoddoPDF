using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DdoddoPDF.Core;

/// <summary>형광펜 색.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HighlightColor { Yellow, Green, Pink }

/// <summary>쪽 크기에 대한 비율(0.0-1.0)로 적은 네모. 회전하기 전 쪽 기준이라 확대·회전과 관계없이 같은 자리를 가리킨다.</summary>
public readonly record struct NormRect(double X, double Y, double Width, double Height)
{
    /// <summary>포인트 단위 네모를 쪽 크기(포인트)로 나눠 비율로 바꾼다.</summary>
    public static NormRect FromPoints(TextRect r, double pageWidth, double pageHeight)
        => new(r.X / pageWidth, r.Y / pageHeight, r.Width / pageWidth, r.Height / pageHeight);

    public TextRect ToPoints(double pageWidth, double pageHeight)
        => new(X * pageWidth, Y * pageHeight, Width * pageWidth, Height * pageHeight);

    public bool Contains(double nx, double ny) => nx >= X && nx <= X + Width && ny >= Y && ny <= Y + Height;
}

/// <summary>
/// 형광펜 하나. Page 는 0부터 시작하는 쪽 번호, Rects 는 같은 쪽에서 고른 글자 줄마다의 네모.
/// </summary>
public sealed record PdfAnnotation(string Id, int Page, HighlightColor Color, string Memo, IReadOnlyList<NormRect> Rects)
{
    public const int MaxMemoLength = 500;

    public static PdfAnnotation Create(int page, HighlightColor color, string? memo, IEnumerable<NormRect> rects)
        => new(Guid.NewGuid().ToString("N"), page, color, ClampMemo(memo), rects.ToArray());

    public static string ClampMemo(string? memo)
    {
        string m = (memo ?? "").Trim();
        return m.Length > MaxMemoLength ? m[..MaxMemoLength] : m;
    }

    public bool Hit(double nx, double ny) => Rects.Any(r => r.Contains(nx, ny));
}

/// <summary>
/// PDF 마다 형광펜·메모를 <c>%LOCALAPPDATA%\DdoddoPDF\annotations\&lt;파일경로해시&gt;.json</c> 에 따로 둔다.
/// 원본 PDF 는 건드리지 않는다. 쓸 때는 임시 파일에 쓴 뒤 바꿔치기해서 도중에 끊겨도 기존 파일이 남는다.
/// </summary>
public sealed class PdfAnnotationStore
{
    private const int FormatVersion = 2;   // 2: 손글씨(InkStrokes)·문구 편집(TextEdits). 1 파일도 그대로 읽는다
    private const int MaxAnnotations = 5000;
    private const int MaxRectsPerAnnotation = 2000;
    private const long MaxFileBytes = 20L * 1024 * 1024;
    // 손글씨·문구 편집의 저장 상한. 다 채워도 파일이 MaxFileBytes 를 넘지 않아야 한다(넘으면 읽을 때 깨진 파일로 친다).
    private const int MaxStrokes = 5000;
    private const int MaxPointsPerStroke = 4000;
    private const int MaxTotalPoints = 500_000;
    private const int MaxTextEdits = 1000;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _directory;

    public PdfAnnotationStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoPDF", "annotations"))
    {
    }

    public PdfAnnotationStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
    }

    /// <summary>PDF 경로(대소문자 무시)를 해시한 저장 파일 이름. 같은 경로는 늘 같은 이름이다.</summary>
    public static string HashPath(string pdfPath)
    {
        string full = Path.GetFullPath(pdfPath).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32].ToLowerInvariant();
    }

    public string FilePathFor(string pdfPath) => Path.Combine(_directory, HashPath(pdfPath) + ".json");

    private sealed class FileModel
    {
        public int Version { get; set; } = FormatVersion;
        public string? Source { get; set; }
        public List<PdfAnnotation>? Annotations { get; set; }
        public List<InkStroke>? InkStrokes { get; set; }
        public List<TextOverlayEdit>? TextEdits { get; set; }
    }

    // 읽을 때는 항목마다 따로 해석해서, 한 항목이 깨졌거나 모르는 색이어도 나머지는 살린다.
    private sealed class ReadModel
    {
        public List<JsonElement>? Annotations { get; set; }
        public List<JsonElement>? InkStrokes { get; set; }
        public List<JsonElement>? TextEdits { get; set; }
    }

    private sealed class ReadAnnotation
    {
        public string? Id { get; set; }
        public int Page { get; set; }
        public string? Color { get; set; }
        public string? Memo { get; set; }
        public List<NormRect>? Rects { get; set; }
    }

    private static PdfAnnotation? ParseOne(JsonElement element)
    {
        try
        {
            var dto = element.Deserialize<ReadAnnotation>(JsonOptions);
            if (dto?.Rects == null) return null;
            var color = Enum.TryParse<HighlightColor>(dto.Color, ignoreCase: true, out var c) && Enum.IsDefined(c) ? c : HighlightColor.Yellow;
            return new PdfAnnotation(dto.Id ?? "", dto.Page, color, dto.Memo ?? "", dto.Rects);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }

    /// <summary>저장된 글자 형광펜만 읽는다.</summary>
    public IReadOnlyList<PdfAnnotation> Load(string pdfPath) => LoadMarks(pdfPath).Annotations;

    /// <summary>
    /// 저장된 것을 모두 읽는다. 파일이 없으면 빈 것. JSON 이 깨졌으면 그 파일을 <c>.bad</c> 로 치워 두고 빈 것을 돌려준다
    /// (다음 저장 때 깨진 파일이 덮어써지지 않고 남는다). 읽은 값은 범위를 벗어나면 고치거나 버린다.
    /// </summary>
    public PageMarks LoadMarks(string pdfPath)
    {
        string file = FilePathFor(pdfPath);
        try
        {
            if (!File.Exists(file)) return PageMarks.Empty;
            if (new FileInfo(file).Length > MaxFileBytes) { Quarantine(file); return PageMarks.Empty; }
            var model = JsonSerializer.Deserialize<ReadModel>(File.ReadAllText(file, Encoding.UTF8), JsonOptions);
            if (model == null) { Quarantine(file); return PageMarks.Empty; }
            return new PageMarks(
                Sanitize((model.Annotations ?? []).Select(ParseOne)),
                SanitizeInk((model.InkStrokes ?? []).Select(Parse<InkStroke>)),
                SanitizeTexts((model.TextEdits ?? []).Select(Parse<TextOverlayEdit>)));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            Quarantine(file);
            return PageMarks.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PageMarks.Empty;
        }
    }

    private static T? Parse<T>(JsonElement element) where T : class
    {
        try { return element.Deserialize<T>(JsonOptions); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException) { return null; }
    }

    private static IReadOnlyList<InkStroke> SanitizeInk(IEnumerable<InkStroke?> source)
    {
        var result = new List<InkStroke>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int total = 0;
        foreach (var s in source)
        {
            if (s == null || s.Page < 0 || s.Points == null || !double.IsFinite(s.Width)) continue;
            var points = s.Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
                .Take(MaxPointsPerStroke)
                .Select(p => new NormPoint(Math.Clamp(p.X, 0, 1), Math.Clamp(p.Y, 0, 1)))
                .ToArray();
            if (points.Length == 0 || total + points.Length > MaxTotalPoints) continue;
            total += points.Length;
            result.Add(new InkStroke(UniqueId(s.Id, ids), s.Page, Enum.IsDefined(s.Kind) ? s.Kind : InkKind.Pen,
                MarkStyle.TryParseColor(s.Color, out _) ? s.Color : MarkStyle.Black,
                Math.Clamp(s.Width, InkStroke.MinWidth, InkStroke.MaxWidth),
                double.IsFinite(s.Opacity) ? Math.Clamp(s.Opacity, 0.05, 1) : 1, points));
            if (result.Count >= MaxStrokes) break;
        }
        return result;
    }

    private static IReadOnlyList<TextOverlayEdit> SanitizeTexts(IEnumerable<TextOverlayEdit?> source)
    {
        var result = new List<TextOverlayEdit>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in source)
        {
            if (t == null || t.Page < 0 || !Enum.IsDefined(t.Kind) || !double.IsFinite(t.FontSize)) continue;
            if (ClampRect(t.Box) is not { } box) continue;
            string text = t.Text ?? "";
            if (text.Length > TextOverlayEdit.MaxTextLength) text = text[..TextOverlayEdit.MaxTextLength];
            if (t.Kind == TextEditKind.Add && string.IsNullOrWhiteSpace(text)) continue;
            string? background = t.Kind != TextEditKind.Replace ? null
                : MarkStyle.TryParseColor(t.Background, out _) ? t.Background : MarkStyle.White;
            result.Add(new TextOverlayEdit(UniqueId(t.Id, ids), t.Page, t.Kind, box, text,
                Math.Clamp(t.FontSize, TextOverlayEdit.MinFontSize, TextOverlayEdit.MaxFontSize),
                MarkStyle.TryParseColor(t.Color, out _) ? t.Color : MarkStyle.Black, background));
            if (result.Count >= MaxTextEdits) break;
        }
        return result;
    }

    private static string UniqueId(string? id, HashSet<string> ids)
    {
        string result = string.IsNullOrWhiteSpace(id) || id.Length > 64 || ids.Contains(id) ? Guid.NewGuid().ToString("N") : id;
        ids.Add(result);
        return result;
    }

    private static NormRect? ClampRect(NormRect r)
    {
        if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.Width) || !double.IsFinite(r.Height)) return null;
        double x = Math.Clamp(r.X, 0, 1), y = Math.Clamp(r.Y, 0, 1);
        double w = Math.Min(r.Width, 1 - x), h = Math.Min(r.Height, 1 - y);
        return w <= 0 || h <= 0 ? null : new NormRect(x, y, w, h);
    }

    /// <summary>글자 형광펜만 바꿔 저장한다. 손글씨와 문구 편집은 그대로 둔다.</summary>
    public void Save(string pdfPath, IReadOnlyList<PdfAnnotation> annotations)
        => SaveMarks(pdfPath, LoadMarks(pdfPath) with { Annotations = annotations });

    /// <summary>모두 저장한다. 남길 것이 없으면 저장 파일을 지운다.</summary>
    public void SaveMarks(string pdfPath, PageMarks marks)
    {
        string file = FilePathFor(pdfPath);
        if (marks.IsEmpty)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        Directory.CreateDirectory(_directory);
        var model = new FileModel
        {
            Source = Path.GetFileName(pdfPath),
            Annotations = Sanitize(marks.Annotations).ToList(),
            InkStrokes = SanitizeInk(marks.Ink).ToList(),
            TextEdits = SanitizeTexts(marks.Texts).ToList(),
        };
        string temp = file + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(model, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>그 PDF 의 저장 파일 전체를 지운다.</summary>
    public void Delete(string pdfPath)
    {
        string file = FilePathFor(pdfPath);
        if (File.Exists(file)) File.Delete(file);
    }

    private static void Quarantine(string file)
    {
        try { File.Move(file, file + ".bad", overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 못 치워도 빈 목록으로 계속한다 */ }
    }

    /// <summary>쪽 번호·좌표·색·메모가 정상 범위인 것만 남긴다. 좌표는 0-1 안으로 맞춘다.</summary>
    internal static IReadOnlyList<PdfAnnotation> Sanitize(IEnumerable<PdfAnnotation?> source)
    {
        var result = new List<PdfAnnotation>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in source)
        {
            if (a == null || a.Page < 0 || a.Rects == null) continue;
            var rects = new List<NormRect>();
            foreach (var r in a.Rects.Take(MaxRectsPerAnnotation))
                if (ClampRect(r) is { } clamped) rects.Add(clamped);
            if (rects.Count == 0) continue;
            string id = string.IsNullOrWhiteSpace(a.Id) || !ids.Add(a.Id) ? Guid.NewGuid().ToString("N") : a.Id;
            ids.Add(id);
            var color = Enum.IsDefined(a.Color) ? a.Color : HighlightColor.Yellow;
            result.Add(new PdfAnnotation(id, a.Page, color, PdfAnnotation.ClampMemo(a.Memo), rects));
            if (result.Count >= MaxAnnotations) break;
        }
        return result;
    }
}
