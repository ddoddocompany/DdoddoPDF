namespace DdoddoPDF.Core;

/// <summary>
/// 쪽을 그릴 때마다 수십 MB 짜리 배열(큰 개체 힙)을 새로 만들지 않도록, 다 쓴 픽셀 버퍼를 조금만 모아 두었다가 다시 준다.
/// 모아 두는 양에 상한이 있어 메모리를 오래 붙잡지 않는다.
/// </summary>
public static class PixelBufferPool
{
    /// <summary>모아 두는 버퍼 전체 크기 상한.</summary>
    public const long MaxRetainedBytes = 96L * 1024 * 1024;
    private const int MaxRetainedCount = 6;
    private const int MinPooledBytes = 256 * 1024;      // 이보다 작은 것은 그냥 새로 만든다

    private static readonly object Gate = new();
    private static readonly List<byte[]> Free = [];
    private static long _retained;

    /// <summary>지금 모아 둔 바이트(시험용).</summary>
    public static long RetainedBytes { get { lock (Gate) return _retained; } }

    /// <summary>size 바이트 이상인 버퍼. 내용은 지워져 있지 않다.</summary>
    public static byte[] Rent(int size)
    {
        if (size >= MinPooledBytes)
        {
            lock (Gate)
            {
                int best = -1;
                for (int i = 0; i < Free.Count; i++)
                {
                    int len = Free[i].Length;
                    // 너무 큰 버퍼를 작은 쪽에 주면 낭비라서 2배까지만 쓴다.
                    if (len >= size && len <= (long)size * 2 && (best < 0 || len < Free[best].Length)) best = i;
                }
                if (best >= 0)
                {
                    var buf = Free[best];
                    Free.RemoveAt(best);
                    _retained -= buf.Length;
                    return buf;
                }
            }
        }
        return new byte[size];
    }

    public static void Return(byte[] buffer)
    {
        if (buffer.Length < MinPooledBytes || buffer.Length > MaxRetainedBytes) return;
        lock (Gate)
        {
            if (Free.Any(b => ReferenceEquals(b, buffer))) return;
            // 가장 오래 쉰 것부터 버려 상한 안에 맞춘다.
            while (Free.Count > 0 && (Free.Count >= MaxRetainedCount || _retained + buffer.Length > MaxRetainedBytes))
            {
                _retained -= Free[0].Length;
                Free.RemoveAt(0);
            }
            Free.Add(buffer);
            _retained += buffer.Length;
        }
    }

    /// <summary>모아 둔 것을 모두 놓는다(문서를 닫을 때).</summary>
    public static void Clear()
    {
        lock (Gate) { Free.Clear(); _retained = 0; }
    }
}
