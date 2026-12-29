using System.Text;
using System.Text.Json;

namespace DdoddoPDF.Core;

/// <summary>사용자가 꽂은 책갈피 하나. Page 는 0부터.</summary>
public sealed record PdfBookmark(int Page, string Title, DateTime CreatedUtc)
{
    public const int MaxTitleLength = 200;

    public static string DefaultTitle(int page) => $"{page + 1}쪽";

    /// <summary>앞뒤 빈칸과 줄바꿈을 정리하고 길이를 줄인다. 비어 있으면 "n쪽".</summary>
    public static string CleanTitle(string? title, int page)
    {
        string t = (title ?? "").ReplaceLineEndings(" ").Trim();
        if (t.Length > MaxTitleLength) t = t[..MaxTitleLength];
        return t.Length == 0 ? DefaultTitle(page) : t;
    }

    public static PdfBookmark Create(int page, string? title = null) => new(page, CleanTitle(title, page), DateTime.UtcNow);
}

/// <summary>
/// PDF 마다 책갈피를 <c>%LOCALAPPDATA%\DdoddoPDF\bookmarks\&lt;파일경로해시&gt;.json</c> 에 따로 둔다.
/// <see cref="PdfAnnotationStore"/> 와 같은 방식: 원본 PDF 는 건드리지 않고, 임시 파일에 쓴 뒤 바꿔치기한다.
/// 한 쪽에 책갈피는 하나이고 목록은 늘 쪽 순서다.
/// </summary>
public sealed class PdfBookmarkStore
{
    private const int FormatVersion = 1;
    public const int MaxBookmarks = 2000;
    private const long MaxFileBytes = 5L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _directory;

    public PdfBookmarkStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoPDF", "bookmarks"))
    {
    }

    public PdfBookmarkStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
    }

    public string FilePathFor(string pdfPath) => Path.Combine(_directory, PdfAnnotationStore.HashPath(pdfPath) + ".json");

    private sealed class FileModel
    {
        public int Version { get; set; } = FormatVersion;
        public string? Source { get; set; }
        public List<PdfBookmark>? Bookmarks { get; set; }
    }

    // 읽을 때는 항목마다 따로 해석해서, 한 항목이 깨져도 나머지는 살린다.
    private sealed class ReadModel
    {
        public List<JsonElement>? Bookmarks { get; set; }
    }

    private static PdfBookmark? ParseOne(JsonElement element)
    {
        try
        {
            // 쪽 번호가 없는 항목이 1쪽 책갈피로 둔갑하지 않게 한다.
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(nameof(PdfBookmark.Page), out _)) return null;
            return element.Deserialize<PdfBookmark>(JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }

    /// <summary>저장된 책갈피를 읽는다. 파일이 없으면 빈 목록. JSON 이 깨졌으면 <c>.bad</c> 로 치워 두고 빈 목록.</summary>
    public IReadOnlyList<PdfBookmark> Load(string pdfPath)
    {
        string file = FilePathFor(pdfPath);
        try
        {
            if (!File.Exists(file)) return [];
            if (new FileInfo(file).Length > MaxFileBytes) { Quarantine(file); return []; }
            var model = JsonSerializer.Deserialize<ReadModel>(File.ReadAllText(file, Encoding.UTF8), JsonOptions);
            if (model == null) { Quarantine(file); return []; }
            return Normalize((model.Bookmarks ?? []).Select(ParseOne));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            Quarantine(file);
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>책갈피 목록을 저장한다. 비어 있으면 저장 파일을 지운다.</summary>
    public void Save(string pdfPath, IReadOnlyList<PdfBookmark> bookmarks)
    {
        string file = FilePathFor(pdfPath);
        var clean = Normalize(bookmarks);
        if (clean.Count == 0)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        Directory.CreateDirectory(_directory);
        var model = new FileModel { Source = Path.GetFileName(pdfPath), Bookmarks = [.. clean] };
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

    private static void Quarantine(string file)
    {
        try { File.Move(file, file + ".bad", overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 못 치워도 빈 목록으로 계속한다 */ }
    }

    /// <summary>음수 쪽을 버리고, 같은 쪽은 먼저 온 것만 남기고, 제목을 정리해 쪽 순서로 돌려준다.</summary>
    public static IReadOnlyList<PdfBookmark> Normalize(IEnumerable<PdfBookmark?> source)
    {
        var byPage = new SortedDictionary<int, PdfBookmark>();
        foreach (var b in source)
        {
            if (b == null || b.Page < 0 || byPage.ContainsKey(b.Page)) continue;
            byPage.Add(b.Page, b with { Title = PdfBookmark.CleanTitle(b.Title, b.Page) });
            if (byPage.Count >= MaxBookmarks) break;
        }
        return byPage.Values.ToList();
    }

    /// <summary>그 쪽에 책갈피가 있으면 빼고 없으면 넣은 새 목록.</summary>
    public static IReadOnlyList<PdfBookmark> Toggle(IReadOnlyList<PdfBookmark> list, int page)
        => list.Any(b => b.Page == page) ? Remove(list, page) : Normalize(list.Append(PdfBookmark.Create(page)));

    public static IReadOnlyList<PdfBookmark> Remove(IReadOnlyList<PdfBookmark> list, int page)
        => Normalize(list.Where(b => b.Page != page));

    public static IReadOnlyList<PdfBookmark> Rename(IReadOnlyList<PdfBookmark> list, int page, string? title)
        => Normalize(list.Select(b => b.Page == page ? b with { Title = PdfBookmark.CleanTitle(title, page) } : b));
}
