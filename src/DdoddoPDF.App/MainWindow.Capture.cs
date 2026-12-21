using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DdoddoPDF.App;

/// <summary><c>--capture-screenshot</c>: 화면 밖에 띄운 창을 PNG 로 저장하고 바로 끝낸다.</summary>
public partial class MainWindow
{
    private async Task CaptureAndExitAsync(string outputPath, string? documentPath)
    {
        int exitCode = 1;
        try
        {
            ShowTab(null);
            if (documentPath != null)
            {
                await OpenFileAsync(documentPath);
                if (_tabs.Active == null) return;   // 열지 못한 문서. finally 에서 실패로 끝낸다
                await ShowOutlineForCaptureAsync();
            }
            await WaitForRenderAsync();
            SaveScreenshot(outputPath);
            exitCode = 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        finally
        {
            Application.Current.Shutdown(exitCode);
        }
    }

    private async Task ShowOutlineForCaptureAsync()
    {
        if (_tabs.Active is not { IsMarkdown: false } tab) return;
        for (int i = 0; i < 20 && tab.Outline.Count == 0; i++) await Task.Delay(100);
        if (tab.Outline.Count == 0) return;
        SidePanel.SelectedItem = OutlineTab;
        await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.ApplicationIdle);
        // 고른 항목의 색까지 보이게 첫 항목을 골라 둔다.
        if (Outline.ItemContainerGenerator.ContainerFromIndex(0) is TreeViewItem first) first.IsSelected = true;
    }

    private async Task WaitForRenderAsync()
    {
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            if (!MdActive && !Pages.HasPendingRender && i >= 5) break;
            if (MdActive && i >= 10) break;
        }
        await Task.Delay(500);   // 미리보기 그림은 낮은 우선순위라 조금 더 기다린다
        await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.ApplicationIdle);
    }

    private void SaveScreenshot(string outputPath)
    {
        // 창의 첫 자식은 바탕색까지 칠한 안쪽 영역이다. 창 자체를 그리면 테두리 자리가 빈다.
        var root = (FrameworkElement)VisualTreeHelper.GetChild(this, 0);
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string full = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var stream = File.Create(full);
        encoder.Save(stream);
    }
}
