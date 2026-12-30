using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;
using Microsoft.Win32;

namespace DdoddoPDF.App;

/// <summary>"보기"·"도구" 메뉴: 두 쪽 보기, 문서 정보, 쪽 그림 저장, 영역 캡처.</summary>
public partial class MainWindow
{
    private bool _exporting, _openingInfo;

    private void InitTools()
    {
        ApplyViewSettings();
        Pages.RegionCaptureChanged += (_, _) =>
            CaptureBar.Visibility = Pages.IsRegionCapturing ? Visibility.Visible : Visibility.Collapsed;
        Pages.RegionSelected += async r => await CopyRegionAsync(r);
    }

    // ---------- 보기 ----------

    /// <summary>설정의 보기 방식을 화면에 반영한다.</summary>
    private void ApplyViewSettings()
        => Pages.SetSpread(App.Settings.DefaultView == DefaultViewMode.TwoPage, App.Settings.TwoPageShowCover);

    private void SetView(bool twoPage, bool showCover)
    {
        var view = twoPage ? DefaultViewMode.TwoPage : DefaultViewMode.Continuous;
        App.TrySaveSettings(App.Settings with { DefaultView = view, TwoPageShowCover = showCover });
        ApplyViewSettings();
        UpdatePageUi();
        UpdateZoomUi();
        FocusContent();
    }

    internal ContextMenu BuildViewMenu()
    {
        bool two = Pages.TwoPage, cover = Pages.ShowCover;
        var menu = new ContextMenu();
        menu.Items.Add(CheckItem("한 쪽씩 이어 보기", !two, () => SetView(false, cover)));
        menu.Items.Add(CheckItem("두 쪽 나란히 보기", two, () => SetView(true, cover)));
        menu.Items.Add(new Separator());
        var coverItem = CheckItem("첫 쪽(표지)은 따로 보기", cover, () => SetView(true, !cover));
        coverItem.IsEnabled = two;
        menu.Items.Add(coverItem);
        return menu;
    }

    internal ContextMenu BuildToolsMenu()
    {
        var menu = new ContextMenu();
        bool pdf = _doc != null;
        MenuItem ForPdf(MenuItem item) { item.IsEnabled = pdf; return item; }

        menu.Items.Add(ForPdf(MenuAction("펜·편집 도구", "Ctrl+E", ToggleEditBar)));
        menu.Items.Add(ForPdf(MenuAction("편집 포함 PDF 저장…", "Ctrl+S", async () => await SaveEditedPdfAsync())));
        menu.Items.Add(new Separator());
        menu.Items.Add(ForPdf(MenuAction("문서 정보…", "Ctrl+D", async () => await ShowDocumentInfoAsync())));
        menu.Items.Add(ForPdf(MenuAction("이 쪽을 그림으로 저장…", "Ctrl+Shift+S", async () => await SavePageImageAsync())));
        menu.Items.Add(ForPdf(MenuAction("영역을 골라 복사", "Ctrl+Shift+C", ToggleRegionCapture)));
        menu.Items.Add(ForPdf(MenuAction(IsBookmarked(Pages.CurrentPage) ? "이 쪽 책갈피 빼기" : "이 쪽에 책갈피 꽂기", "Ctrl+B", ToggleBookmark)));
        menu.Items.Add(ForPdf(MenuAction("AI 요약 패널", "Ctrl+Shift+A", ToggleAiPanel)));
        menu.Items.Add(MenuAction("AI 요약 설정·플랜…", "", ShowProPlan));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuAction("Word 문서를 PDF로 열기…", "", async () => await PickAndOpenAsync(wordOnly: true)));
        menu.Items.Add(CheckItem("PDF 인쇄 받기 (자동 열기)", App.Settings.PrintWatchEnabled, TogglePrintWatch));
        menu.Items.Add(MenuAction("PDF로 인쇄 설정 안내…", "", ShowPrintGuide));
        return menu;
    }

    private static MenuItem CheckItem(string header, bool isChecked, Action action)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem MenuAction(string header, string gesture, Action action)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture };
        item.Click += (_, _) => action();
        return item;
    }

    private void ViewMenu_Click(object sender, RoutedEventArgs e) => OpenMenu((UIElement)sender, BuildViewMenu());
    private void ToolsMenu_Click(object sender, RoutedEventArgs e) => OpenMenu((UIElement)sender, BuildToolsMenu());

    private static void OpenMenu(UIElement anchor, ContextMenu menu)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // ---------- 문서 정보 ----------

    private async Task ShowDocumentInfoAsync()
    {
        if (_openingInfo) return;              // 단축키를 연달아 눌러도 창은 하나
        _openingInfo = true;
        try
        {
            if (await CreateDocumentInfoWindowAsync() is { } window) window.ShowDialog();
        }
        finally { _openingInfo = false; }
    }

    private async Task<DocumentInfoWindow?> CreateDocumentInfoWindowAsync()
    {
        if (_tabs.Active is not { Doc: { } doc } tab || doc.PageCount == 0) return null;
        PdfMetadata meta;
        try { meta = await doc.GetMetadataAsync(); }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException) { return null; }
        if (!ReferenceEquals(_tabs.Active, tab)) return null;   // 읽는 사이 탭이 바뀌었다

        long? size = null;
        try { size = new FileInfo(tab.Path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 파일이 옮겨졌으면 크기는 모른다 */ }

        int page = Math.Clamp(Pages.CurrentPage, 0, doc.PageCount - 1);
        var sections = DocumentInfoWindow.Describe(tab.Path, size, doc.PageCount, page, doc.PageSizes[page], PageSizeText(doc, page), meta);
        return new DocumentInfoWindow(sections) { Owner = this };
    }

    // ---------- 쪽을 그림으로 저장 ----------

    private async Task SavePageImageAsync()
    {
        if (_exporting || _tabs.Active is not { Doc: { } doc } tab || Pages.CurrentPage < 0) return;
        Pages.CancelRegionCapture();
        int page = Pages.CurrentPage;
        var dlg = new SaveFileDialog
        {
            Title = $"{page + 1}쪽을 그림으로 저장",
            Filter = "PNG 그림 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = $"{Path.GetFileNameWithoutExtension(tab.Path)}-{page + 1}쪽.png",
        };
        if (dlg.ShowDialog(this) != true) return;
        if (!ReferenceEquals(_tabs.Active, tab) || !ReferenceEquals(_doc, doc)) return;

        _exporting = true;
        try
        {
            var image = await Pages.RenderPageImageAsync(page);
            if (image == null) { Toast.Show("그림을 저장하지 못했어요", false); return; }
            await Task.Run(() => WritePng(image, dlg.FileName));
            Toast.Show($"{page + 1}쪽을 그림으로 저장했어요", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PdfException or ObjectDisposedException or OutOfMemoryException or ExternalException)
        {
            Toast.Show("그림을 저장하지 못했어요", false);
            MessageBox.Show(this, $"그림을 저장하지 못했어요.\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _exporting = false; }
    }

    /// <summary>임시 파일에 다 쓴 뒤 바꿔치기해서, 실패해도 있던 파일이 깨지지 않게 한다. 그림은 Freeze 된 것이어야 한다.</summary>
    internal static void WritePng(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        string temp = path + ".tmp";
        try
        {
            using (var stream = File.Create(temp)) encoder.Save(stream);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    // ---------- 영역 캡처 ----------

    private void ToggleRegionCapture()
    {
        if (Pages.IsRegionCapturing) { Pages.CancelRegionCapture(); return; }
        if (_doc == null) return;
        CloseFind();
        Pages.BeginRegionCapture();
        Pages.Focus();
    }

    private void CaptureCancel_Click(object sender, RoutedEventArgs e)
    {
        Pages.CancelRegionCapture();
        Pages.Focus();
    }

    private async Task CopyRegionAsync(Rect region)
    {
        bool ok = false;
        try
        {
            var image = await Pages.RenderRegionAsync(region);
            ok = image != null && await TryCopyImageAsync(image);
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException or OutOfMemoryException or ExternalException) { }
        Toast.Show(ok ? "고른 부분을 그림으로 복사했어요" : "복사하지 못했어요", ok);
    }

    // 다른 프로그램이 잠깐 클립보드를 잡고 있을 수 있어 몇 번 다시 시도한다.
    private static async Task<bool> TryCopyImageAsync(BitmapSource image)
    {
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.SetImage(image); return true; }
            catch (ExternalException) { await Task.Delay(60); }
        }
        return false;
    }
}
