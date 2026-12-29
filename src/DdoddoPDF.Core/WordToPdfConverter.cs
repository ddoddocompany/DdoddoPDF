using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace DdoddoPDF.Core;

/// <summary>Word 문서를 PDF 로 바꾸지 못한 까닭. Message 는 사용자에게 그대로 보인다.</summary>
public sealed class WordConvertException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>변환 방법 하나(MS Word, LibreOffice).</summary>
public interface IWordConvertEngine
{
    string Name { get; }
    bool IsAvailable { get; }
    Task ConvertAsync(string inputPath, string outputPdfPath, CancellationToken cancel);
}

/// <summary>
/// .docx·.doc·.rtf 를 PDF 로 바꾼다. MS Word 가 있으면 Word 로, 없거나 실패하면 LibreOffice 로.
/// 바꾼 PDF 는 <c>%LOCALAPPDATA%\DdoddoPDF\converted\&lt;해시&gt;\이름.pdf</c> 에 둔다. 원본이 그대로면 다시 바꾸지 않는다.
/// </summary>
public sealed class WordToPdfConverter
{
    public static readonly IReadOnlyList<string> Extensions = [".docx", ".doc", ".rtf"];

    private readonly IReadOnlyList<IWordConvertEngine> _engines;
    private readonly string _directory;

    public WordToPdfConverter()
        : this([new MsWordEngine(), new LibreOfficeEngine()],
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoPDF", "converted"))
    {
    }

    public WordToPdfConverter(IReadOnlyList<IWordConvertEngine> engines, string directory)
    {
        _engines = engines;
        _directory = Path.GetFullPath(directory);
    }

    public static bool IsWordPath(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>바꾼 PDF 가 놓일 자리. 원본의 경로·크기·고친 시각이 같으면 같은 자리다.</summary>
    public string OutputPathFor(string inputPath)
    {
        var info = new FileInfo(inputPath);
        string key = $"{info.FullName.ToUpperInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24].ToLowerInvariant();
        return Path.Combine(_directory, hash, Path.GetFileNameWithoutExtension(info.Name) + ".pdf");
    }

    public async Task<string> ConvertAsync(string inputPath, CancellationToken cancel = default)
    {
        string input = Path.GetFullPath(inputPath);
        if (!IsWordPath(input)) throw new WordConvertException("Word 문서(.docx, .doc, .rtf)만 바꿀 수 있어요.");
        if (!File.Exists(input)) throw new WordConvertException("파일을 찾을 수 없어요.");
        string output = OutputPathFor(input);
        if (File.Exists(output) && new FileInfo(output).Length > 0) return output;

        var available = _engines.Where(e => e.IsAvailable).ToList();
        if (available.Count == 0)
            throw new WordConvertException("이 PC에서 Word 문서를 PDF로 바꿀 프로그램을 찾지 못했어요.\n" +
                "Microsoft Word 또는 무료인 LibreOffice(https://ko.libreoffice.org)를 설치한 뒤 다시 열어 주세요.");

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // 끝까지 만든 파일만 제자리에 놓는다.
        string temp = Path.Combine(Path.GetDirectoryName(output)!, $"{Guid.NewGuid():N}.pdf");
        var errors = new List<string>();
        foreach (var engine in available)
        {
            try
            {
                await engine.ConvertAsync(input, temp, cancel).ConfigureAwait(false);
                if (!File.Exists(temp) || new FileInfo(temp).Length == 0) throw new WordConvertException("PDF 가 만들어지지 않았어요.");
                File.Move(temp, output, overwrite: true);
                return output;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { errors.Add($"{engine.Name}: {ex.Message}"); }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        throw new WordConvertException("Word 문서를 PDF로 바꾸지 못했어요.\n" + string.Join("\n", errors));
    }
}

/// <summary>설치된 Microsoft Word 를 화면에 띄우지 않고 불러 바꾼다. 문서의 매크로는 실행하지 않는다.</summary>
public sealed class MsWordEngine : IWordConvertEngine
{
    private const int ExportFormatPdf = 17;             // wdExportFormatPDF
    private const int ForceDisableMacros = 3;           // msoAutomationSecurityForceDisable
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public string Name => "Microsoft Word";
    public bool IsAvailable => OperatingSystem.IsWindows() && Type.GetTypeFromProgID("Word.Application") != null;

    public Task ConvertAsync(string inputPath, string outputPdfPath, CancellationToken cancel)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { if (OperatingSystem.IsWindows()) Run(inputPath, outputPdfPath); done.SetResult(); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "DdoddoPDF.Word" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(Timeout, cancel);
    }

    [SupportedOSPlatform("windows")]
    private static void Run(string input, string output)
    {
        var type = Type.GetTypeFromProgID("Word.Application") ?? throw new WordConvertException("Word 를 찾을 수 없어요.");
        dynamic? word = null, documents = null, document = null;
        try
        {
            word = Activator.CreateInstance(type)!;
            word.Visible = false;
            word.DisplayAlerts = 0;
            word.AutomationSecurity = ForceDisableMacros;
            documents = word.Documents;
            // 읽기 전용, 최근 문서에 남기지 않음. 틀린 암호를 미리 주면 암호 문서에서 창을 띄우지 않고 실패한다.
            document = documents.Open(input, false, true, false, "\u0001");
            document.ExportAsFixedFormat(output, ExportFormatPdf);
        }
        finally
        {
            if (document != null)
            {
                try { document.Close(false); } catch (COMException) { }
                Marshal.FinalReleaseComObject(document);
            }
            if (documents != null) Marshal.FinalReleaseComObject(documents);
            if (word != null)
            {
                try { word.Quit(false); } catch (COMException) { }
                Marshal.FinalReleaseComObject(word);
            }
        }
    }
}

/// <summary>LibreOffice 의 화면 없는 변환(<c>soffice --headless --convert-to pdf</c>).</summary>
public sealed class LibreOfficeEngine : IWordConvertEngine
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public string Name => "LibreOffice";
    public bool IsAvailable => Find() != null;

    private static string? Find()
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];
        return roots.Where(r => r.Length > 0)
            .Select(r => Path.Combine(r, "LibreOffice", "program", "soffice.exe"))
            .FirstOrDefault(File.Exists);
    }

    public async Task ConvertAsync(string inputPath, string outputPdfPath, CancellationToken cancel)
    {
        string soffice = Find() ?? throw new WordConvertException("LibreOffice 를 찾을 수 없어요.");
        string work = Path.Combine(Path.GetTempPath(), "ddoddopdf-lo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var psi = new ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true };
            // 사용자가 쓰고 있는 LibreOffice 와 겹치지 않게 따로 된 설정 폴더를 쓴다.
            psi.ArgumentList.Add("-env:UserInstallation=" + new Uri(Path.Combine(work, "profile")).AbsoluteUri);
            foreach (var a in new[] { "--headless", "--norestore", "--convert-to", "pdf", "--outdir", work, inputPath })
                psi.ArgumentList.Add(a);

            using var process = Process.Start(psi) ?? throw new WordConvertException("LibreOffice 를 시작하지 못했어요.");
            try { await process.WaitForExitAsync(cancel).WaitAsync(Timeout, cancel).ConfigureAwait(false); }
            catch
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                throw;
            }

            string made = Path.Combine(work, Path.GetFileNameWithoutExtension(inputPath) + ".pdf");
            if (!File.Exists(made)) throw new WordConvertException($"PDF 가 만들어지지 않았어요. (종료 코드 {process.ExitCode})");
            File.Move(made, outputPdfPath, overwrite: true);
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
