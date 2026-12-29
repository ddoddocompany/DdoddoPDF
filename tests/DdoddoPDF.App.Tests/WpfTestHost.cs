using System.Windows.Threading;

namespace DdoddoPDF.App.Tests;

/// <summary>화면 요소 시험용: STA 스레드에서 실행하고, 필요할 때 디스패처 큐를 비워 준다.</summary>
internal static class WpfTestHost
{
    public static void RunSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                // 앱 화면 스레드와 같이, await 뒤가 이 스레드로 돌아오게 한다.
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                body();
            }
            catch (Exception ex) { error = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(90))) throw new TimeoutException("STA 시험이 90초 안에 끝나지 않았다.");
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>쌓인 디스패처 작업(Background 이상)을 한 번 처리한다.</summary>
    public static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>조건이 참이 될 때까지 디스패처를 돌린다. 시간이 지나면 false.</summary>
    public static bool PumpUntil(Func<bool> condition, int timeoutMs = 15000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            DoEvents();
            Thread.Sleep(5);
        }
        return true;
    }
}
