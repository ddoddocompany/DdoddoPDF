using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary><c>--capture-screenshot</c>: 화면 밖에 띄운 창을 PNG 로 저장하고 바로 끝낸다.</summary>
public partial class MainWindow
{
    private async Task CaptureAndExitAsync(string outputPath, string? documentPath)
    {
        int exitCode = 1;
        try
        {
            string scene = Environment.GetEnvironmentVariable("DDODDOPDF_CAPTURE_SCENE") ?? "";
            ShowTab(null);
            if (scene is "two" or "menu") Pages.SetSpread(true, true);
            if (documentPath != null)
            {
                await OpenFileAsync(documentPath);
                if (_tabs.Active == null) return;   // 열지 못한 문서. finally 에서 실패로 끝낸다
                await ShowOutlineForCaptureAsync();
            }
            await WaitForRenderAsync();
            await CaptureSceneAsync(scene, outputPath);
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

    /// <summary>장면마다 화면을 만들어 저장한다. 빈 문자열이면 지금 창 그대로.</summary>
    private async Task CaptureSceneAsync(string scene, string outputPath)
    {
        switch (scene)
        {
            case "two":
                Pages.GoToPage(1);
                await WaitForRenderAsync();
                break;
            case "bookmarks" when _tabs.Active is { } tab:
                tab.Bookmarks = PdfBookmarkStore.Normalize(
                [
                    PdfBookmark.Create(0),
                    PdfBookmark.Create(1, "시험에 나오는 부분: 표와 그림을 다시 확인하기 (긴 메모 줄바꿈 확인)"),
                    PdfBookmark.Create(2, "참고 문헌"),
                ]);
                SidePanel.SelectedItem = BookmarksTab;
                RefreshBookmarks();
                await WaitForRenderAsync();
                break;
            case "region":
                ToggleRegionCapture();
                Pages.ShowRegionBox(new Rect(120, 90, 360, 220));
                Toast.Show("고른 부분을 그림으로 복사했어요", true);
                await Task.Delay(600);
                break;
            case "info":
                if (await CreateDocumentInfoWindowAsync() is { } info) await SaveWindowAsync(info, outputPath);
                return;
            case "settings":
                await SaveWindowAsync(new SettingsWindow { Owner = this }, outputPath);
                return;
            case "help":
                await SaveWindowAsync(new HelpWindow { Owner = this }, outputPath);
                return;
            case "ai" when _doc != null:
                SetAiPanel(true);
                await WaitForRenderAsync();
                break;
            case "plan":
                await SaveWindowAsync(new ProPlanWindow(Ai) { Owner = this }, outputPath);
                return;
            case "menu":
                SaveMenu(BuildViewMenu(), outputPath);
                SaveMenu(BuildToolsMenu(), Path.ChangeExtension(outputPath, ".tools.png"));
                return;
        }
        SaveScreenshot(outputPath);
    }

    /// <summary>대화 창을 화면 밖에 띄워 촬영하고 닫는다.</summary>
    private async Task SaveWindowAsync(Window window, string outputPath)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -32000;
        window.ShowActivated = false;
        window.Show();
        try
        {
            await Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            await Task.Delay(300);
            SaveElement((FrameworkElement)VisualTreeHelper.GetChild(window, 0), outputPath);
        }
        finally { window.Close(); }
    }

    // 메뉴는 열지 않고(열면 사용자 화면에 나타난다) 크기를 잡아 그대로 그린다.
    private void SaveMenu(ContextMenu menu, string outputPath)
    {
        menu.Measure(new Size(600, 600));
        menu.Arrange(new Rect(menu.DesiredSize));
        menu.UpdateLayout();
        SaveElement(menu, outputPath);
    }

    // 창의 첫 자식은 바탕색까지 칠한 안쪽 영역이다. 창 자체를 그리면 테두리 자리가 빈다.
    private void SaveScreenshot(string outputPath) => SaveElement((FrameworkElement)VisualTreeHelper.GetChild(this, 0), outputPath);

    private void SaveElement(FrameworkElement root, string outputPath)
    {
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
