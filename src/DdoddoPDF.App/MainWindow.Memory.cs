using System.Runtime;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace DdoddoPDF.App;

/// <summary>창을 내리거나 60초 동안 손대지 않으면 그림 메모리를 놓는다.</summary>
public partial class MainWindow
{
    internal static readonly TimeSpan IdleTrimAfter = TimeSpan.FromSeconds(60);
    private DispatcherTimer? _idleTimer;

    private void InitMemoryTrim()
    {
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = IdleTrimAfter };
        _idleTimer.Tick += (_, _) =>
        {
            _idleTimer.Stop();          // 다시 손댈 때까지 한 번만
            TrimMemory(minimized: false);
        };
        PreviewMouseMove += (_, _) => RestartIdleTimer();
        PreviewMouseDown += (_, _) => RestartIdleTimer();
        PreviewMouseWheel += (_, _) => RestartIdleTimer();
        PreviewKeyDown += (_, _) => RestartIdleTimer();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) TrimMemory(minimized: true);
            else
            {
                Pages.RefreshVisible();
                RestartIdleTimer();
            }
        };
        Closed += (_, _) => _idleTimer.Stop();
        _idleTimer.Start();
    }

    private void RestartIdleTimer()
    {
        _idleTimer?.Stop();
        _idleTimer?.Start();
    }

    internal void TrimMemory(bool minimized)
    {
        Pages.TrimMemory(releaseOffscreen: minimized);
        Thumbs.TrimMemory();
        if (!minimized) return;
        // 그림은 운영체제 메모리를 쥐고 있어, 수거를 한 번 돌려야 실제로 돌려준다. 화면이 내려가 있어 멈춤이 보이지 않는다.
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
