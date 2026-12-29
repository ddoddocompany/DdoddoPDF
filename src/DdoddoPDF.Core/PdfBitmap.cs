namespace DdoddoPDF.Core;

/// <summary>
/// 그려진 쪽 한 장. BGRA 32비트, 위에서 아래로.
/// <see cref="Pixels"/> 는 돌려받은 버퍼라 <c>Stride * Height</c> 바이트보다 길 수 있다(앞에서부터 그만큼만 쓴다).
/// 다 쓴 뒤 <see cref="Dispose"/> 하면 버퍼를 다음 렌더에 다시 쓴다. 부르지 않아도 안전하다(그냥 가비지 수집된다).
/// </summary>
public sealed class PdfBitmap : IDisposable
{
    private byte[]? _pixels;

    public PdfBitmap(int width, int height, int stride, byte[] pixels)
    {
        Width = width;
        Height = height;
        Stride = stride;
        _pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }

    /// <summary>화면 픽셀. <see cref="Dispose"/> 한 뒤에는 쓰지 않는다.</summary>
    public byte[] Pixels => _pixels ?? throw new ObjectDisposedException(nameof(PdfBitmap));

    /// <summary>실제로 쓰인 바이트 수.</summary>
    public int ByteCount => Stride * Height;

    public void Dispose()
    {
        var pixels = Interlocked.Exchange(ref _pixels, null);
        if (pixels != null) PixelBufferPool.Return(pixels);
    }
}
