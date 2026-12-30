using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>보기 회전, 전체 화면(F11), 발표 모드(F5), 링크 열기.</summary>
public partial class MainWindow
{
    private const int MaxPixelSide = 8000;

    private bool _fullScreen;
    private WindowState _stateBeforeFullScreen;

    private bool _presenting;
    private bool _presentFromFullScreen;
    private int _presentPage;
    private int _presentVersion;

    // ---------- 회전 ----------

    private void Rotate_Click(object sender, RoutedEventArgs e) => RotateView(+1);

    private void RotateView(int quarterTurns)
    {
        if (_doc == null) return;
        Pages.SetRotation(Pages.Rotation + quarterTurns);
        Pages.Focus();
    }

    // ---------- 전체 화면 ----------

    private void ToggleFullScreen()
    {
        if (_tabs.Active == null && !_fullScreen) return;
        SetFullScreen(!_fullScreen);
    }

    private void SetFullScreen(bool on)
    {
        if (_fullScreen == on) return;
        _fullScreen = on;
        if (on)
        {
            _stateBeforeFullScreen = WindowState;
            WindowState = WindowState.Normal;      // 최대화 상태에서 테두리를 없애면 작업 표시줄이 남는다
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullScreen;
        }
        var chrome = on ? Visibility.Collapsed : Visibility.Visible;
        TabBar.Visibility = chrome;
        ToolBarPanel.Visibility = chrome;
        if (on) { Pages.Tool = EditTool.None; EditBar.Visibility = Visibility.Collapsed; }
        StatusBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        UpdateAiPanel();
        ShowPanel(_panelWanted);                   // 전체 화면이면 패널을 접고, 돌아오면 원래대로
        FocusContent();
    }

    // ---------- 발표 모드 ----------

    private void StartPresentation()
    {
        if (_doc == null || _doc.PageCount == 0 || _presenting) return;
        Pages.CancelRegionCapture();
        _presenting = true;
        _presentFromFullScreen = _fullScreen;
        if (!_fullScreen) SetFullScreen(true);
        _presentPage = Math.Clamp(Pages.CurrentPage, 0, _doc.PageCount - 1);
        PresentView.Visibility = Visibility.Visible;
        PresentView.Focus();
        _ = ShowPresentPageAsync();
    }

    private void StopPresentation()
    {
        if (!_presenting) return;
        _presenting = false;
        _presentVersion++;
        PresentView.Visibility = Visibility.Collapsed;
        PresentImage.Source = null;
        if (!_presentFromFullScreen) SetFullScreen(false);
        Pages.GoToPage(_presentPage);
        Pages.Focus();
    }

    private void HandlePresentKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Escape: case Key.F5: StopPresentation(); break;
            case Key.Right: case Key.Down: case Key.PageDown: case Key.Space: case Key.Enter: StepPresent(+1); break;
            case Key.Left: case Key.Up: case Key.PageUp: case Key.Back: StepPresent(-1); break;
            case Key.Home: GoPresent(0); break;
            case Key.End: GoPresent(int.MaxValue); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Present_LeftDown(object sender, MouseButtonEventArgs e) { StepPresent(+1); e.Handled = true; }
    private void Present_RightDown(object sender, MouseButtonEventArgs e) { StepPresent(-1); e.Handled = true; }
    private void Present_SizeChanged(object sender, SizeChangedEventArgs e) { if (_presenting) _ = ShowPresentPageAsync(); }

    private void StepPresent(int dir) => GoPresent(_presentPage + dir);

    private void GoPresent(int page)
    {
        if (_doc == null) return;
        page = Math.Clamp(page, 0, _doc.PageCount - 1);
        if (page == _presentPage) return;
        _presentPage = page;
        _ = ShowPresentPageAsync();
    }

    private async Task ShowPresentPageAsync()
    {
        var doc = _doc;
        if (doc == null || !_presenting) return;
        int version = ++_presentVersion;
        int page = _presentPage, rot = Pages.Rotation;
        PresentPageText.Text = $"{page + 1} / {doc.PageCount}";

        var dpi = VisualTreeHelper.GetDpi(this);
        double availW = PresentView.ActualWidth * dpi.DpiScaleX, availH = PresentView.ActualHeight * dpi.DpiScaleY;
        if (availW < 1 || availH < 1) return;
        var (w, h) = doc.PageSizes[page];
        var (dw, dh) = PageRotation.DisplaySize(rot, w, h);
        double scale = Math.Min(Math.Min(availW / dw, availH / dh), MaxPixelSide / Math.Max(dw, dh));
        int pw = Math.Max(1, (int)Math.Round(dw * scale)), ph = Math.Max(1, (int)Math.Round(dh * scale));

        // 덧붙인 것이 있는 쪽은 그것까지 합쳐 그린다. 덮어 고친 원래 문구가 발표에 드러나면 안 된다.
        if (MarkPainter.HasMarks(Pages.Marks, page))
        {
            try
            {
                var composed = await Pages.RenderPageImageAsync(page, scale * 72);
                if (version == _presentVersion && _presenting && composed != null) PresentImage.Source = composed;
            }
            catch (Exception ex) when (ex is PdfException or ObjectDisposedException or OutOfMemoryException) { }
            return;
        }

        PdfBitmap? bmp;
        try { bmp = await doc.RenderPageAsync(page, pw, ph, () => version == _presentVersion, rotation: rot); }
        catch { return; }
        if (bmp == null) return;
        WriteableBitmap wb;
        try
        {
            if (version != _presentVersion || !_presenting) return;
            wb = new WriteableBitmap(pw, ph, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Bgr32, null);
            wb.WritePixels(new Int32Rect(0, 0, pw, ph), bmp.Pixels, bmp.Stride, 0);
        }
        finally { bmp.Dispose(); }
        wb.Freeze();
        PresentImage.Source = wb;
    }

    // ---------- 링크 ----------

    private void OnLinkActivated(PageLink link)
    {
        if (link.IsInternal) { Pages.GoToPage(link.TargetPage); return; }
        ConfirmAndOpenUri(link.Uri);
    }

    /// <summary>PDF 와 마크다운이 함께 쓴다: http, https, mailto 만, 묻고 나서 기본 프로그램으로 연다.</summary>
    private void ConfirmAndOpenUri(string? target)
    {
        if (!PageLink.IsOpenableUri(target)) return;   // http, https, mailto 가 아니면 열지 않는다
        string uri = target!.Trim();
        var r = MessageBox.Show(this, $"이 주소를 열까요?\n\n{uri}", Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, $"주소를 열 수 없습니다.\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
