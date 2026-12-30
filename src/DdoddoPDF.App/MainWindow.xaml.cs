using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DdoddoPDF.Core;
using Microsoft.Win32;

namespace DdoddoPDF.App;

public partial class MainWindow : Window
{
    private static readonly double[] ZoomSteps = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4, 6, 8];
    private const string FitWidthText = "너비 맞춤", FitPageText = "쪽 맞춤", ActualText = "실제 크기";

    private readonly RenderQueue _queue = RenderQueue.Shared;
    private PdfDocument? _doc;
    private bool _updatingZoomBox;
    private bool _panelWanted = true;
    private double _panelWidth = 260;
    private const double PanelMinWidth = 200, PanelMaxWidth = 600;

    public MainWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        // 낮은 해상도에서 처음 크기가 화면을 넘지 않게 한다.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        ThemeManager.Changed += RepaintMarkdownFind;
        Closed += (_, _) => ThemeManager.Changed -= RepaintMarkdownFind;
        ZoomBox.ItemsSource = new[] { FitWidthText, FitPageText, ActualText, "50%", "75%", "100%", "125%", "150%", "200%", "300%", "400%" };
        Pages.CurrentPageChanged += (_, _) => { UpdatePageUi(); Thumbs.SetCurrentPage(Pages.CurrentPage); UpdateBookmarkButton(); };
        Thumbs.PageChosen += i => Pages.GoToPage(i);
        Pages.ZoomChanged += (_, _) => UpdateZoomUi();
        Pages.LinkActivated += OnLinkActivated;
        InitAnnotations();
        InitTools();
        InitEdit();
        InitAi();
        InitMemoryTrim();
        Closed +=(_, _) => { _printWatcher?.Dispose(); ShutdownTabs(); _queue.Dispose(); };
        Loaded += async (_, _) =>
        {
            if (App.CaptureOutputPath is { } capture)
            {
                await CaptureAndExitAsync(capture, App.CaptureDocumentPath);
                return;
            }
            ShowTab(null);
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1) await OpenFileAsync(args[1]);
            else if (App.Settings.ReopenLastDocuments)
                foreach (var path in App.Settings.LastOpenFiles.Where(File.Exists)) await OpenFileAsync(path);
            ApplyPrintWatch();
        };
    }

    // ---------- 열기 ----------

    private async void Open_Click(object sender, RoutedEventArgs e) => await PickAndOpenAsync();

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            await OpenFileAsync(files[0]);
    }

    private async Task PickAndOpenAsync(bool wordOnly = false)
    {
        var dlg = new OpenFileDialog
        {
            Filter = wordOnly ? "Word 문서 (*.docx;*.doc;*.rtf)|*.docx;*.doc;*.rtf" : "문서 (*.pdf;*.md;*.markdown;*.docx;*.doc;*.rtf)|*.pdf;*.md;*.markdown;*.docx;*.doc;*.rtf|PDF 문서 (*.pdf)|*.pdf|마크다운 문서 (*.md;*.markdown)|*.md;*.markdown|Word 문서 (*.docx;*.doc;*.rtf)|*.docx;*.doc;*.rtf|모든 파일 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true) await OpenFileAsync(dlg.FileName);
    }

    // ---------- 목차 ----------

    private async Task LoadOutlineAsync(DocTab tab)
    {
        IReadOnlyList<OutlineNode> nodes;
        if (tab.Doc == null) return;
        try { nodes = await tab.Doc.GetOutlineAsync(); }
        catch { return; }   // 목차를 못 읽어도 문서는 본다
        tab.Outline = nodes;
        if (ReferenceEquals(_tabs.Active, tab)) ShowOutline(nodes);
    }

    private void ShowOutline(IReadOnlyList<OutlineNode> nodes)
    {
        Outline.ItemsSource = nodes;
        OutlineTab.Visibility = nodes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // 목차 탭을 보던 중에 목차 없는 문서로 가면 미리보기로. 책갈피 탭은 그대로 둔다.
        if (nodes.Count == 0 && ReferenceEquals(SidePanel.SelectedItem, OutlineTab)) SidePanel.SelectedItem = ThumbsTab;
    }

    private void Outline_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) => GoToOutline(e.NewValue);

    // 이미 고른 항목을 다시 눌러도 그 쪽으로 간다.
    private void Outline_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock { DataContext: OutlineNode node }) GoToOutline(node);
    }

    private void GoToOutline(object? item)
    {
        if (item is OutlineNode { PageIndex: >= 0 } node) Pages.GoToPage(node.PageIndex);
    }

    // ---------- 단축키 ----------

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        bool md = MdActive;
        if (_savingEdits) { e.Handled = true; return; }
        if (_presenting) { HandlePresentKey(e); return; }
        // 영역 캡처 중의 Esc 는 찾기 닫기·전체 화면 끝내기보다 먼저 캡처를 취소한다.
        if (e.Key == Key.Escape && Pages.IsRegionCapturing) { e.Handled = true; Pages.CancelRegionCapture(); return; }
        if (e.Key == Key.Escape && AiPanelOpen && AiPanel.IsKeyboardFocusWithin) { e.Handled = true; EscapeAiPanel(); return; }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.A) { e.Handled = true; ToggleAiPanel(); return; }
        if (HandleEditKeys(e)) return;
        if (HandleTextKeys(e)) return;
        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; ToggleFullScreen(); }
        else if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; StartPresentation(); }
        else if (e.Key == Key.Escape && _fullScreen && e.OriginalSource != PageBox) { e.Handled = true; SetFullScreen(false); }
        else if (ctrl && e.Key == Key.R) { e.Handled = true; RotateView(+1); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.R) { e.Handled = true; RotateView(-1); }
        else if (e.Key == Key.F1) { e.Handled = true; ShowHelp(); }
        else if (e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; TogglePanel(); }
        else if (ctrl && e.Key == Key.O) { e.Handled = true; await PickAndOpenAsync(); }
        else if (ctrl && e.Key == Key.W) { e.Handled = true; if (_tabs.Active is { } t) CloseTab(t); }
        else if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; SwitchTab(+1); }
        else if (e.Key == Key.Tab && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { e.Handled = true; SwitchTab(-1); }
        else if (ctrl && e.Key == Key.P) { e.Handled = true; Print(); }
        else if (ctrl && e.Key == Key.H && !md && e.OriginalSource is not TextBox) { e.Handled = true; HighlightSelection(); }
        else if (ctrl && e.Key == Key.D) { e.Handled = true; await ShowDocumentInfoAsync(); }
        else if (ctrl && e.Key == Key.B) { e.Handled = true; ToggleBookmark(); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S) { e.Handled = true; await SavePageImageAsync(); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C) { e.Handled = true; ToggleRegionCapture(); }
        else if (ctrl && e.Key == Key.G) { e.Handled = true; if (_doc != null) PageBox.Focus(); }
        else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add)) { e.Handled = true; StepZoom(+1); }
        else if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract)) { e.Handled = true; StepZoom(-1); }
        else if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0)) { e.Handled = true; ResetZoomToWidth(); }
        else if (Outline.IsKeyboardFocusWithin && e.Key is Key.Left or Key.Right or Key.Home or Key.End) return;   // 목차 안 이동에 쓴다
        else if (BookmarkList.IsKeyboardFocusWithin && e.Key is Key.Home or Key.End or Key.PageUp or Key.PageDown) return;   // 책갈피 목록 안 이동
        else if (AiPanel.IsKeyboardFocusWithin && e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown) return;
        else if (!md && e.OriginalSource is not TextBox && Keyboard.Modifiers == ModifierKeys.None)
        {
            // 쪽 단위 이동(마크다운 화면은 뷰어가 직접 스크롤한다). 편집 칸에 있을 때는 건드리지 않는다.
            switch (e.Key)
            {
                case Key.PageDown: case Key.Right when !CanScrollHorizontally(): Pages.StepPage(+1); e.Handled = true; break;
                case Key.PageUp: case Key.Left when !CanScrollHorizontally(): Pages.StepPage(-1); e.Handled = true; break;
                case Key.Home: Pages.GoToPage(0); e.Handled = true; break;
                case Key.End: Pages.GoToPage(Pages.PageCount - 1); e.Handled = true; break;
            }
        }
    }

    private bool CanScrollHorizontally() => Pages.ScrollableWidth > 0;

    private void Help_Click(object sender, RoutedEventArgs e) => ShowHelp();

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (new SettingsWindow { Owner = this }.ShowDialog() != true) return;
        ApplyViewSettings();
        ApplyPrintWatch();
        UpdatePageUi();
        UpdateZoomUi();
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void Support_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void ShowHelp() => new HelpWindow { Owner = this }.ShowDialog();

    // ---------- 패널 ----------

    private void TogglePanel_Click(object sender, RoutedEventArgs e) => TogglePanel();

    private void TogglePanel()
    {
        if (_fullScreen) return;
        _panelWanted = !_panelWanted;
        ShowPanel(_panelWanted);
    }

    private void ShowPanel(bool show)
    {
        show &= _doc != null && !_fullScreen && !AiCrowdsSidePanel;
        if (!show && PanelColumn.ActualWidth > 0) _panelWidth = PanelColumn.ActualWidth;
        PanelColumn.MinWidth = show ? PanelMinWidth : 0;
        PanelColumn.MaxWidth = show ? PanelMaxWidth : 0;
        PanelColumn.Width = new GridLength(show ? _panelWidth : 0);
        Splitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (AiPanelOpen) UpdateAiLayout();
        if (show) Thumbs.SetCurrentPage(Pages.CurrentPage);
    }

    /// <summary>모니터 배율이 바뀌면 미리보기 그림을 새 배율로 다시 그린다.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Thumbs.SetDocument(_doc);
        Thumbs.SetCurrentPage(Pages.CurrentPage);
    }

    // ---------- 쪽 이동 ----------

    private void Prev_Click(object sender, RoutedEventArgs e) => Pages.StepPage(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Pages.StepPage(+1);

    private void PageBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => PageBox.SelectAll();

    private void PageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (int.TryParse(PageBox.Text.Trim(), out int n)) Pages.GoToPage(n - 1);
            UpdatePageUi();
            Pages.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape) { UpdatePageUi(); Pages.Focus(); e.Handled = true; }
    }

    private void UpdatePageUi()
    {
        int count = Pages.PageCount;
        PageCountText.Text = $"/ {count}";
        if (!PageBox.IsKeyboardFocused) PageBox.Text = count > 0 ? (Pages.CurrentPage + 1).ToString() : "";
        StatusPage.Text = count > 0 ? $"{StatusPageNumbers()} / {count}쪽" : MdActive ? "마크다운 문서" : "";
        StatusSize.Text = PageSizeText(Pages.Document, Pages.CurrentPage);
        PrevButton.IsEnabled = Pages.CanStep(-1);
        NextButton.IsEnabled = Pages.CanStep(+1);
    }

    /// <summary>두 쪽이 나란히 있으면 "2-3", 아니면 "2".</summary>
    private string StatusPageNumbers()
    {
        var (first, n) = Pages.CurrentRow;
        return Pages.TwoPage && n > 1 ? $"{first + 1}-{first + n}" : (Pages.CurrentPage + 1).ToString();
    }

    // ---------- 확대 ----------

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => StepZoom(+1);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => StepZoom(-1);
    private void FitWidth_Click(object sender, RoutedEventArgs e) => ResetZoomToWidth();

    private void FitPage_Click(object sender, RoutedEventArgs e)
    {
        if (MdActive) SetActiveZoom(1);   // 마크다운은 쪽이 없어 100%로 돌린다
        else { Pages.SetMode(ZoomMode.FitPage); UpdateZoomUi(); }
    }

    /// <summary>PDF 는 너비 맞춤, 마크다운은 100%.</summary>
    private void ResetZoomToWidth()
    {
        if (MdActive) SetActiveZoom(1);
        else { Pages.SetMode(ZoomMode.FitWidth); UpdateZoomUi(); }
    }

    /// <summary>지금 보는 화면의 확대 배율(1 = 100%).</summary>
    private double ActiveZoom => ActiveViewer is { } v ? v.ZoomPercent / 100 : Pages.Zoom;

    private void SetActiveZoom(double zoom)
    {
        if (ActiveViewer is { } v) v.SetZoomPercent(zoom * 100);
        else Pages.SetZoom(zoom);
        UpdateZoomUi();
    }

    private void StepZoom(int dir)
    {
        double z = ActiveZoom;
        double min = MdActive ? MarkdownViewer.MinZoomPercent / 100 : PagesView.MinZoom;
        double max = MdActive ? MarkdownViewer.MaxZoomPercent / 100 : PagesView.MaxZoom;
        double next = dir > 0
            ? ZoomSteps.FirstOrDefault(s => s > z + 1e-3, max)
            : ZoomSteps.LastOrDefault(s => s < z - 1e-3, min);
        SetActiveZoom(Math.Clamp(next, min, max));
    }

    private void ZoomBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingZoomBox || ZoomBox.SelectedItem is not string s) return;
        ApplyZoomText(s);
    }

    private void ZoomBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyZoomText(ZoomBox.Text);
        FocusContent();
        e.Handled = true;
    }

    private void ApplyZoomText(string s)
    {
        if (MdActive)
        {
            // 마크다운은 맞춤 항목을 100%로 본다.
            if (s == FitWidthText || s == FitPageText || s == ActualText) SetActiveZoom(1);
            else if (double.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double mp) && mp > 0)
                SetActiveZoom(mp / 100);
            else UpdateZoomUi();
            return;
        }
        if (s == FitWidthText) Pages.SetMode(ZoomMode.FitWidth);
        else if (s == FitPageText) Pages.SetMode(ZoomMode.FitPage);
        else if (s == ActualText) Pages.SetZoom(1);
        else if (double.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p > 0)
            Pages.SetZoom(p / 100);
        UpdateZoomUi();
    }

    private void UpdateZoomUi()
    {
        _updatingZoomBox = true;
        ZoomBox.SelectedItem = null;
        ZoomBox.Text = $"{Math.Round(ActiveZoom * 100)}%";
        _updatingZoomBox = false;
        StatusZoom.Text = $"확대 {Math.Round(ActiveZoom * 100)}%";
    }

    /// <summary>쪽 크기(포인트, 1pt = 1/72인치)를 밀리미터와 대표 용지 이름으로 적는다.</summary>
    internal static string PageSizeText(PdfDocument? doc, int index)
    {
        if (doc == null || index < 0 || index >= doc.PageSizes.Count) return "";
        var (w, h) = doc.PageSizes[index];
        double mmW = w * 25.4 / 72, mmH = h * 25.4 / 72;
        string text = $"{mmW:0} × {mmH:0} mm";
        (string Name, double A, double B)[] papers = [("A3", 297, 420), ("A4", 210, 297), ("A5", 148, 210), ("B5", 176, 250), ("Letter", 215.9, 279.4), ("Legal", 215.9, 355.6)];
        double lo = Math.Min(mmW, mmH), hi = Math.Max(mmW, mmH);
        foreach (var (name, a, b) in papers)
            if (Math.Abs(lo - a) <= 2 && Math.Abs(hi - b) <= 2) return $"{name} · {text}";
        return text;
    }
}
