using System.Windows;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>Word 문서를 PDF 로 바꿔 열기, PDF 인쇄 받기 폴더 감시.</summary>
public partial class MainWindow
{
    private readonly WordToPdfConverter _wordConverter = new();
    private readonly HashSet<string> _converting = new(StringComparer.OrdinalIgnoreCase);
    private PrintDropWatcher? _printWatcher;

    // ---------- Word ----------

    private async Task OpenWordAsync(string source, int startPage)
    {
        if (!_converting.Add(source)) return;
        ShowBusy($"{System.IO.Path.GetFileName(source)} 문서를 PDF 로 바꾸는 중…");
        string converted;
        try { converted = await _wordConverter.ConvertAsync(source); }
        catch (Exception ex) when (ex is WordConvertException or System.IO.IOException or UnauthorizedAccessException or TimeoutException)
        {
            ShowOpenError(ex);
            return;
        }
        finally
        {
            _converting.Remove(source);
            if (_converting.Count == 0) HideBusy();
        }
        await OpenFileAsync(converted, startPage, source);
    }

    private void ShowBusy(string text)
    {
        BusyText.Text = text;
        BusyBar.Visibility = Visibility.Visible;
    }

    private void HideBusy() => BusyBar.Visibility = Visibility.Collapsed;

    // ---------- PDF 인쇄 받기 ----------

    /// <summary>설정에 맞춰 감시를 켜거나 끈다.</summary>
    private void ApplyPrintWatch()
    {
        string? folder = !App.IsCapturing && App.Settings.PrintWatchEnabled
            ? PrintDropWatcher.ResolveFolder(App.Settings.PrintWatchFolder) : null;
        if (string.Equals(folder, _printWatcher?.Folder, StringComparison.OrdinalIgnoreCase)) return;
        _printWatcher?.Dispose();
        _printWatcher = null;
        if (folder == null) return;

        try
        {
            var watcher = new PrintDropWatcher(folder);
            watcher.Ready += path => Dispatcher.InvokeAsync(() => OpenPrintedAsync(path));
            watcher.Start();
            _printWatcher = watcher;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, $"PDF 인쇄 받기 폴더를 지켜볼 수 없어요.\n{folder}\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task OpenPrintedAsync(string path)
    {
        // 인쇄 준비나 저장 중에는 탭을 바꾸지 않는다. 끝나면 연다.
        while (_printing != null || _savingEdits) await Task.Delay(500);
        // 같은 이름으로 다시 인쇄했으면 옛 내용을 띄워 둔 탭은 닫고 다시 연다.
        if (_tabs.FindByPath(System.IO.Path.GetFullPath(path)) is { } stale) CloseTab(stale);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        await OpenFileAsync(path);
        Toast.Show("인쇄한 PDF 를 열었어요", true);
    }

    private void TogglePrintWatch()
    {
        bool enable = !App.Settings.PrintWatchEnabled;
        App.TrySaveSettings(App.Settings with { PrintWatchEnabled = enable });
        ApplyPrintWatch();
        if (enable && _printWatcher != null) Toast.Show("PDF 인쇄 받기를 켰어요", true);
        else if (!enable) Toast.Show("PDF 인쇄 받기를 껐어요", true);
    }

    private PrintGuideWindow CreatePrintGuide()
        => new(PrintDropWatcher.ResolveFolder(App.Settings.PrintWatchFolder), App.Settings.PrintWatchEnabled) { Owner = this };

    private void ShowPrintGuide()
    {
        var guide = CreatePrintGuide();
        guide.ShowDialog();
        if (guide.EnableRequested && !App.Settings.PrintWatchEnabled) TogglePrintWatch();
    }
}
