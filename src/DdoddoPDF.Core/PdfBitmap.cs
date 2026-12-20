namespace DdoddoPDF.Core;

/// <summary>그려진 쪽 한 장. BGRA 32비트, 위에서 아래로.</summary>
public sealed record PdfBitmap(int Width, int Height, int Stride, byte[] Pixels);
