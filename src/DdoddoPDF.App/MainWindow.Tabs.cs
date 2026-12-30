using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>탭 하나가 가진 문서 상태. PDF 탭은 <see cref="Doc"/>, 마크다운 탭은 <see cref="Viewer"/> 를 가진다.</summary>
internal sealed class DocTab
{
    public PdfDocument? Doc { get; init; }
    public MarkdownViewer? Viewer { get; init; }
    public bool IsMarkdown => Viewer != null;
    public required string Path { get; init; }
    public int Page;
    public ZoomMode Mode = ZoomMode.FitWidth;
    public double Zoom = 1;
    public int Rotation;
    public IReadOnlyList<OutlineNode> Outline { get; set; } = [];
    public PageMarks Marks { get; set; } = PageMarks.Empty;
    public AiTabState Ai { get; } = new();
    public EditHistory<PageMarks> History { get; } = new();
    /// <summary>Word 문서를 바꿔 연 탭이면 원래 Word 파일. 최근 파일·다시 열기에는 이 경로를 남긴다.</summary>
    public string? SourcePath { get; init; }
    public string RecordPath => SourcePath ?? Path;
    public IReadOnlyList<PdfBookmark> Bookmarks { get; set; } = [];
    public bool OutlineTabSelected;
    public bool FindOpen;
    public string FindText = "";
    public bool FindCase;
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>탭 막대, 탭 전환·닫기, 최근 파일.</summary>
public partial class MainWindow
{
    private readonly TabList<DocTab> _tabs = new(t => t.Path);
    private readonly RecentFilesStore _recent = new();

    // ---------- 열기 ----------

    /// <summary>파일을 새 탭으로 연다. source 는 path 가 Word 를 바꾼 PDF 일 때의 원래 파일.</summary>
    private async Task OpenFileAsync(string path, int startPage = -1, string? source = null)
    {
        if (_printing != null)
        {
            MessageBox.Show(this, "인쇄 준비가 끝난 뒤에 다른 문서를 열어 주세요.", Title);
            return;
        }
        string full;
        try { full = System.IO.Path.GetFullPath(path); }
        catch (Exception ex) { ShowOpenError(ex); return; }

        var existing = _tabs.FindByPath(full);
        if (existing != null)
        {
            ActivateTab(existing);
            if (startPage > 0 && !existing.IsMarkdown) Pages.GoToPage(startPage);
            return;
        }

        if (MarkdownFile.IsMarkdownPath(full)) { await OpenMarkdownAsync(full); return; }
        if (WordToPdfConverter.IsWordPath(full)) { await OpenWordAsync(full, startPage); return; }

        PdfDocument doc;
        try { doc = await PdfDocument.OpenAsync(_queue, full); }
        catch (PdfPasswordException) when (!App.IsCapturing)
        {
            var dlg = new PasswordDialog(System.IO.Path.GetFileName(full), pw => PdfDocument.OpenAsync(_queue, full, pw)) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.Result == null) return;   // 취소하면 탭을 만들지 않는다
            doc = dlg.Result;
        }
        catch (Exception ex) { ShowOpenError(ex); return; }

        // 기다리는 사이 같은 파일이 다른 경로로 열렸을 수 있다.
        existing = _tabs.FindByPath(full);
        if (existing != null) { doc.Dispose(); ActivateTab(existing); return; }

        if (startPage < 0) startPage = RememberedPage(source ?? full);
        var tab = new DocTab
        {
            Doc = doc, Path = full, SourcePath = source, Page = Math.Clamp(startPage, 0, Math.Max(0, doc.PageCount - 1)),
            Marks = App.IsCapturing ? PageMarks.Empty : LoadMarks(full),
            Bookmarks = App.IsCapturing ? [] : LoadBookmarks(full),
        };
        switch (App.Settings.DefaultZoom)
        {
            case DefaultZoomMode.FitPage: tab.Mode = ZoomMode.FitPage; break;
            case DefaultZoomMode.ActualSize: tab.Mode = ZoomMode.Custom; tab.Zoom = 1; break;
        }
        SaveActiveState();
        _tabs.Add(tab);
        TryRecord(tab.RecordPath, tab.Page + 1);
        ShowTab(tab);
        _ = LoadOutlineAsync(tab);
    }

    /// <summary>마크다운 파일을 읽어(UTF-8 우선) 새 탭으로 연다.</summary>
    private async Task OpenMarkdownAsync(string full)
    {
        MarkdownDocument parsed;
        try { parsed = await Task.Run(() => MarkdownParser.Parse(MarkdownFile.ReadAllText(full))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.RegularExpressions.RegexMatchTimeoutException or ArgumentException)
        {
            ShowOpenError(ex);
            return;
        }

        // 기다리는 사이 같은 파일이 열렸을 수 있다.
        var existing = _tabs.FindByPath(full);
        if (existing != null) { ActivateTab(existing); return; }

        var viewer = new MarkdownViewer { Visibility = Visibility.Collapsed };
        viewer.Load(parsed, System.IO.Path.GetDirectoryName(full) ?? "");
        viewer.LinkActivated += ConfirmAndOpenUri;
        viewer.RelativeMarkdownActivated += OnRelativeMarkdownLink;
        viewer.ZoomChanged += (_, _) => { if (ReferenceEquals(viewer, ActiveViewer)) UpdateZoomUi(); };
        MdHost.Children.Add(viewer);

        SaveActiveState();
        var tab = new DocTab { Viewer = viewer, Path = full };
        _tabs.Add(tab);
        TryRecord(tab.Path, 1);
        ShowTab(tab);
    }

    /// <summary>마크다운 안의 상대 경로 <c>.md</c> 링크를 눌렀을 때: 안전 검사를 통과한 있는 파일이면 새 탭(이미 열려 있으면 그 탭)으로 연다.</summary>
    private async void OnRelativeMarkdownLink(string url, string? fullPath)
    {
        if (fullPath == null)
        {
            MessageBox.Show(this, $"연결된 문서를 찾을 수 없어요.\n{url}", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await OpenFileAsync(fullPath);
    }

    /// <summary>설정이 켜져 있으면 그 파일을 마지막에 보던 쪽(0부터)을 돌려준다.</summary>
    private int RememberedPage(string fullPath)
    {
        if (App.IsCapturing || !App.Settings.RememberLastPage) return 0;
        var entry = _recent.Load().FirstOrDefault(e => string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        return entry == null ? 0 : Math.Max(0, entry.LastPage - 1);
    }

    private void ShowOpenError(Exception ex)
    {
        // 촬영 모드는 누를 사람이 없으므로 안내 창을 띄우지 않는다.
        if (App.IsCapturing) { Console.Error.WriteLine(ex.Message); return; }
        MessageBox.Show(this, $"파일을 열 수 없습니다.\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------- 전환 ----------

    private void ActivateTab(DocTab tab)
    {
        if (ReferenceEquals(tab, _tabs.Active)) return;
        SaveActiveState();
        _tabs.Activate(tab);
        ShowTab(tab);
    }

    private void SaveActiveState()
    {
        var t = _tabs.Active;
        if (t == null) return;
        if (!t.IsMarkdown)
        {
            t.Page = Math.Max(0, Pages.CurrentPage);
            t.Mode = Pages.Mode;
            t.Zoom = Pages.Zoom;
            t.Rotation = Pages.Rotation;
            t.OutlineTabSelected = ReferenceEquals(SidePanel.SelectedItem, OutlineTab);
        }
        t.FindOpen = FindOpen;
        t.FindText = FindBox.Text;
        t.FindCase = FindCase.IsChecked == true;
    }

    /// <summary>활성 탭(없으면 빈 화면)을 화면에 반영한다.</summary>
    private void ShowTab(DocTab? tab)
    {
        CloseFind();
        bool md = tab?.IsMarkdown == true;
        _doc = tab?.Doc;
        PrintButton.IsEnabled = _doc != null && _printing == null;
        Thumbs.SetDocument(_doc);
        ShowPanel(_panelWanted);
        RotateButton.IsEnabled = _doc != null;
        PageBox.IsEnabled = _doc != null;
        ViewButton.IsEnabled = _doc != null;
        EditButton.IsEnabled = _doc != null;
        if (_doc == null) { Pages.Tool = EditTool.None; EditBar.Visibility = Visibility.Collapsed; }
        Pages.SetDocument(_doc);
        if (tab is { IsMarkdown: false }) Pages.SetMarks(tab.Marks, tab.History);
        UpdateEditBar();
        Pages.SetRotation(tab?.Rotation ?? 0);
        if (tab != null && !md)
        {
            if (tab.Mode == ZoomMode.Custom) Pages.SetZoom(tab.Zoom); else Pages.SetMode(tab.Mode);
            if (tab.Page > 0) Pages.GoToPage(tab.Page);
            Thumbs.SetCurrentPage(Pages.CurrentPage);
        }
        // 마크다운 탭은 탭마다 화면 하나를 두고, 보이는 것만 켠다(스크롤·확대·선택이 그대로 남는다).
        Pages.Visibility = md ? Visibility.Collapsed : Visibility.Visible;
        MdHost.Visibility = md ? Visibility.Visible : Visibility.Collapsed;
        foreach (var other in _tabs.Items)
            if (other.Viewer != null) other.Viewer.Visibility = ReferenceEquals(other, tab) ? Visibility.Visible : Visibility.Collapsed;
        UpdateAiPanel();
        ShowOutline(tab?.Outline ?? []);
        if (tab != null && tab.OutlineTabSelected && tab.Outline.Count > 0) SidePanel.SelectedItem = OutlineTab;
        Title = tab == null ? "또또PDF리더" : $"{tab.Name} - 또또PDF리더";
        EmptyView.Visibility = tab == null ? Visibility.Visible : Visibility.Collapsed;
        StatusBar.Visibility = _fullScreen ? Visibility.Collapsed : Visibility.Visible;
        if (tab == null) RefreshRecent();
        RebuildTabStrip();
        UpdatePageUi();
        UpdateZoomUi();
        RefreshBookmarks();
        if (tab != null)
        {
            if (tab.FindOpen)
            {
                FindBox.Text = tab.FindText;
                FindCase.IsChecked = tab.FindCase;
                OpenFind();
            }
            else FocusContent();
        }
    }

    /// <summary>지금 보는 문서 화면(PDF 쪽 보기 또는 마크다운 화면)에 키보드 초점을 준다.</summary>
    private void FocusContent()
    {
        if (ActiveViewer is { } v) v.Focus(); else Pages.Focus();
    }

    private MarkdownViewer? ActiveViewer => _tabs.Active?.Viewer;
    private bool MdActive => ActiveViewer != null;

    // ---------- 닫기 ----------

    private void CloseTab(DocTab tab)
    {
        if (_printing != null)
        {
            MessageBox.Show(this, "인쇄 준비가 끝난 뒤에 탭을 닫아 주세요.", Title);
            return;
        }
        bool wasActive = ReferenceEquals(tab, _tabs.Active);
        if (wasActive) SaveActiveState();
        TryRecord(tab.RecordPath, tab.Page + 1);
        CancelAi(tab);
        _tabs.Close(tab);
        if (wasActive) ShowTab(_tabs.Active);   // 화면에서 문서를 뗀 뒤에 해제한다.
        else RebuildTabStrip();
        if (tab.Viewer != null) MdHost.Children.Remove(tab.Viewer);
        tab.Doc?.Dispose();
    }

    private void SwitchTab(int direction)
    {
        if (_tabs.Count < 2) return;
        SaveActiveState();
        if (_tabs.Cycle(direction) is { } tab) ShowTab(tab);
    }

    private void TryRecord(string path, int page)
    {
        if (App.IsCapturing) return;
        try { _recent.RecordOpen(path, page); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 기록을 못 남겨도 문서는 본다 */ }
    }

    /// <summary>창을 닫을 때: 모든 탭의 쪽을 기록하고 해제한다. 활성 탭이 가장 최근이 되도록 마지막에 기록한다.</summary>
    private void ShutdownTabs()
    {
        SaveActiveState();
        var active = _tabs.Active;
        foreach (var t in _tabs.Items.Where(t => !ReferenceEquals(t, active))) TryRecord(t.RecordPath, t.Page + 1);
        if (active != null) TryRecord(active.RecordPath, active.Page + 1);
        App.TrySaveSettings(App.Settings with { LastOpenFiles = _tabs.Items.Select(t => t.RecordPath).ToArray() });
        Thumbs.SetDocument(null);
        Pages.SetDocument(null);
        foreach (var t in _tabs.Items) { CancelAi(t); t.Doc?.Dispose(); }
    }

    // ---------- 탭 막대 ----------

    private void RebuildTabStrip()
    {
        TabStrip.Children.Clear();
        TabStrip.Visibility = Visibility.Visible;
        foreach (var tab in _tabs.Items)
        {
            bool active = ReferenceEquals(tab, _tabs.Active);
            var label = new TextBlock
            {
                Text = tab.Name, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = tab.Path,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            };
            var close = new Button
            {
                Content = "×", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(6, 0, 0, 0), MinWidth = 0,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = "탭 닫기 (Ctrl+W)",
                Focusable = false,
            };
            close.SetResourceReference(Control.ForegroundProperty, "Muted");
            label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            var t = tab;
            close.Click += (_, e) => { e.Handled = true; CloseTab(t); };
            var header = new Border
            {
                BorderThickness = new Thickness(1, 1, 1, 0), CornerRadius = new CornerRadius(6, 6, 0, 0),
                Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 0, 2, 0), Cursor = Cursors.Hand,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, close } },
            };
            if (active) header.SetResourceReference(Border.BackgroundProperty, "Surface");
            else header.Background = Brushes.Transparent;
            header.SetResourceReference(Border.BorderBrushProperty, "Line");
            header.MouseLeftButtonDown += (_, _) => ActivateTab(t);
            header.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(t); };
            TabStrip.Children.Add(header);
        }
        var add = new Button { Content = "+", ToolTip = "파일 열기 (Ctrl+O)", Margin = new Thickness(2, 0, 0, 2), Padding = new Thickness(8, 0, 8, 0) };
        add.Click += Open_Click;
        TabStrip.Children.Add(add);
    }

    // ---------- 최근 파일 ----------

    private sealed record RecentItem(RecentFileEntry Entry)
    {
        public string Path => Entry.FilePath;
        public string Name => System.IO.Path.GetFileName(Entry.FilePath);
        public string Folder => System.IO.Path.GetDirectoryName(Entry.FilePath) ?? "";
        public bool Exists => File.Exists(Entry.FilePath);
        public string Info => MarkdownFile.IsMarkdownPath(Entry.FilePath)
            ? $"{Entry.LastOpenedUtc.ToLocalTime():yyyy-MM-dd}"
            : $"{Entry.LastPage}쪽 · {Entry.LastOpenedUtc.ToLocalTime():yyyy-MM-dd}";
    }

    private void RefreshRecent()
    {
        // 촬영한 그림에 사용자의 파일 목록이 들어가지 않게 한다.
        var items = (App.IsCapturing ? [] : _recent.Load()).Select(e => new RecentItem(e)).ToList();
        RecentList.ItemsSource = items;
        RecentSection.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RecentItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: RecentItem item }) await OpenRecentAsync(item);
    }

    private async void RecentList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && RecentList.SelectedItem is RecentItem item) { e.Handled = true; await OpenRecentAsync(item); }
    }

    private async Task OpenRecentAsync(RecentItem item)
    {
        if (!item.Exists)
        {
            var r = MessageBox.Show(this, $"파일을 찾을 수 없습니다.\n{item.Path}\n\n최근 파일 목록에서 지울까요?", Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) { _recent.Remove(item.Path); RefreshRecent(); }
            return;
        }
        await OpenFileAsync(item.Path, App.Settings.RememberLastPage ? Math.Max(0, item.Entry.LastPage - 1) : 0);
    }

    private static RecentItem? ItemOfMenu(object sender)
        => sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: RecentItem item } } } ? item : null;

    private void RecentRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOfMenu(sender) is not { } item) return;
        _recent.Remove(item.Path);
        RefreshRecent();
    }

    private void RecentFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOfMenu(sender) is not { } item) return;
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        if (item.Exists) psi.ArgumentList.Add($"/select,{item.Path}");
        else if (Directory.Exists(item.Folder)) psi.ArgumentList.Add(item.Folder);
        else { MessageBox.Show(this, "폴더를 찾을 수 없습니다.", Title); return; }
        Process.Start(psi);
    }
}
