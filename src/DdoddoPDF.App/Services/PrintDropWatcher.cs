using System.IO;
using System.Text;

namespace DdoddoPDF.App.Services;

/// <summary>
/// "PDF 인쇄 받기 폴더"를 지켜보다가 새 PDF 가 다 써지면 <see cref="Ready"/> 를 부른다(작업 스레드에서).
/// 지켜보기 전부터 있던 파일은 건드리지 않는다. 다른 프로그램이 인쇄하는 동안의 반쪽 파일은 기다린다.
/// </summary>
public sealed class PrintDropWatcher : IDisposable
{
    public const string PrinterName = "DdoddoPDF로 인쇄";

    private readonly string _folder;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _giveUp;
    private readonly object _gate = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long Length, DateTime Written)> _delivered = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _stop = new();
    private FileSystemWatcher? _watcher;

    public PrintDropWatcher(string folder, TimeSpan? interval = null, TimeSpan? giveUp = null)
    {
        _folder = Path.GetFullPath(folder);
        _interval = interval ?? TimeSpan.FromMilliseconds(500);
        _giveUp = giveUp ?? TimeSpan.FromMinutes(5);
    }

    public string Folder => _folder;

    public event Action<string>? Ready;

    /// <summary>기본 폴더: 내 문서 아래 DdoddoPDF_Print.</summary>
    public static string DefaultFolder
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DdoddoPDF_Print");

    /// <summary>설정에 적은 경로. 비었거나 절대 경로가 아니면 기본 폴더.</summary>
    public static string ResolveFolder(string? custom)
    {
        if (string.IsNullOrWhiteSpace(custom)) return DefaultFolder;
        string expanded = Environment.ExpandEnvironmentVariables(custom.Trim());
        return Path.IsPathFullyQualified(expanded) ? expanded : DefaultFolder;
    }

    /// <summary>지켜볼 만한 이름인가. 임시·숨김 파일과 PDF 가 아닌 것은 거른다.</summary>
    public static bool IsCandidate(string path)
    {
        string name = Path.GetFileName(path);
        return name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && name.Length > 4
            && !name.StartsWith('~') && !name.StartsWith('.');
    }

    /// <summary>다 써진 PDF 인가: 쓰는 프로그램이 놓았고, %PDF- 로 시작하고 끝에 %%EOF 가 있다.</summary>
    public static bool IsComplete(string path)
    {
        try
        {
            // 쓰기 공유를 허락하지 않고 열어, 아직 쓰는 중이면 실패하게 한다.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length < 32) return false;
            var head = new byte[5];
            stream.ReadExactly(head);
            if (!head.AsSpan().SequenceEqual("%PDF-"u8)) return false;
            var tail = new byte[(int)Math.Min(2048, stream.Length)];
            stream.Seek(-tail.Length, SeekOrigin.End);
            stream.ReadExactly(tail);
            return Encoding.Latin1.GetString(tail).Contains("%%EOF", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>폴더를 만들고 지켜보기 시작한다. 실패하면 IOException 등이 난다.</summary>
    public void Start()
    {
        if (_watcher != null) return;
        Directory.CreateDirectory(_folder);
        var watcher = new FileSystemWatcher(_folder, "*.pdf")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
            IncludeSubdirectories = false,
        };
        watcher.Created += (_, e) => Consider(e.FullPath);
        watcher.Changed += (_, e) => Consider(e.FullPath);
        watcher.Renamed += (_, e) => Consider(e.FullPath);
        watcher.EnableRaisingEvents = true;
        _watcher = watcher;
    }

    /// <summary>파일 하나를 살펴본다. 이미 기다리는 중이면 아무것도 하지 않는다.</summary>
    private void Consider(string path)
    {
        if (_stop.IsCancellationRequested || !IsCandidate(path)) return;
        lock (_gate) if (!_pending.Add(path)) return;
        _ = WaitUntilStableAsync(path, _stop.Token);
    }

    private async Task WaitUntilStableAsync(string path, CancellationToken stop)
    {
        try
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            (long Length, DateTime Written)? previous = null;
            while (started.Elapsed < _giveUp)
            {
                await Task.Delay(_interval, stop).ConfigureAwait(false);
                var info = new FileInfo(path);
                if (!info.Exists) return;
                var now = (info.Length, info.LastWriteTimeUtc);
                // 크기와 시각이 한 번 더 그대로이고 끝까지 써졌을 때 알린다.
                if (previous == now && IsComplete(path))
                {
                    lock (_gate)
                    {
                        if (_delivered.TryGetValue(path, out var last) && last == now) return;
                        _delivered[path] = now;
                    }
                    Ready?.Invoke(path);
                    return;
                }
                previous = now;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { lock (_gate) _pending.Remove(path); }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _watcher?.Dispose();
        _watcher = null;
    }
}
