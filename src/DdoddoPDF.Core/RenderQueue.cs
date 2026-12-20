using System.Collections.Concurrent;

namespace DdoddoPDF.Core;

/// <summary>PDFium 호출을 전용 스레드 하나에서만 실행하는 작업 큐.
/// PDFium 은 프로세스 전체에 하나뿐이고 스레드 안전하지 않으므로 큐도 하나(Shared)만 둔다.
/// lowPriority 작업(썸네일)은 보통 작업이 없을 때만 실행한다.</summary>
public sealed class RenderQueue : IDisposable
{
    private readonly ConcurrentQueue<Action> _high = new();
    private readonly ConcurrentQueue<Action> _low = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly Thread _thread;
    private volatile bool _closed;

    private static readonly Lazy<RenderQueue> _shared = new(() => new RenderQueue());
    public static RenderQueue Shared => _shared.Value;

    private RenderQueue()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "DdoddoPDF.Render" };
        _thread.Start();
        Run(() => Pdfium.PdfiumNative.FPDF_InitLibrary());
    }

    private void Loop()
    {
        while (true)
        {
            _signal.Wait();
            if (_high.TryDequeue(out var job) || _low.TryDequeue(out job)) job();
            else if (_closed) return;
        }
    }

    public Task<T> Run<T>(Func<T> func, bool lowPriority = false)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_closed) { tcs.SetException(new ObjectDisposedException(nameof(RenderQueue))); return tcs.Task; }
        (lowPriority ? _low : _high).Enqueue(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        _signal.Release();
        return tcs.Task;
    }

    public Task Run(Action action) => Run<object?>(() => { action(); return null; });

    /// <summary>프로그램 끝에서 한 번만 부른다. Shared 는 다시 쓸 수 없다.</summary>
    public void Dispose()
    {
        if (_closed) return;
        Run(() => Pdfium.PdfiumNative.FPDF_DestroyLibrary()).Wait(2000);
        _closed = true;
        _signal.Release();
    }
}
