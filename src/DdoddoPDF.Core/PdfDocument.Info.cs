using System.Runtime.InteropServices;
using DdoddoPDF.Core.Pdfium;

namespace DdoddoPDF.Core;

/// <summary>PDF 가 스스로 적어 둔 문서 정보. 없는 항목은 빈 문자열.</summary>
/// <param name="Creator">원본을 만든 프로그램.</param>
/// <param name="Producer">PDF 로 바꾼 도구.</param>
/// <param name="Version">"1.7" 같은 PDF 버전. 알 수 없으면 빈 문자열.</param>
public sealed record PdfMetadata(string Title, string Author, string Subject, string Keywords, string Creator, string Producer, string Version)
{
    /// <summary>PDFium 의 버전 번호(17)를 "1.7" 로 바꾼다. 범위를 벗어나면 빈 문자열.</summary>
    public static string FormatVersion(int fileVersion)
        => fileVersion is >= 10 and <= 99 ? $"{fileVersion / 10}.{fileVersion % 10}" : "";
}

public sealed unsafe partial class PdfDocument
{
    private const int MaxMetaBytes = 64 * 1024;

    public Task<PdfMetadata> GetMetadataAsync()
        => _queue.Run(() =>
        {
            if (_doc == 0) throw new ObjectDisposedException(nameof(PdfDocument));
            int version = 0;
            if (PdfiumNative.FPDF_GetFileVersion(_doc, &version) == 0) version = 0;
            return new PdfMetadata(
                ReadMeta("Title"u8), ReadMeta("Author"u8), ReadMeta("Subject"u8), ReadMeta("Keywords"u8),
                ReadMeta("Creator"u8), ReadMeta("Producer"u8), PdfMetadata.FormatVersion(version));
        });

    // tag 는 u8 문자열이라 바로 뒤에 0 이 있다.
    private string ReadMeta(ReadOnlySpan<byte> tag)
    {
        fixed (byte* t = tag)
        {
            uint bytes = (uint)PdfiumNative.FPDF_GetMetaText(_doc, t, null, new CULong(0u)).Value;
            if (bytes < 2 || bytes > MaxMetaBytes) return "";
            var buffer = new char[bytes / 2];
            fixed (char* p = buffer)
                PdfiumNative.FPDF_GetMetaText(_doc, t, p, new CULong((uint)(buffer.Length * 2)));
            return new string(buffer).TrimEnd('\0').ReplaceLineEndings(" ").Trim();
        }
    }
}
