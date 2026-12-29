using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DdoddoPDF.Core;
using Microsoft.Win32;

namespace DdoddoPDF.App;

/// <summary>편집 도구 막대(펜·형광펜·지우개·문구 고치기·글 넣기·실행 취소)와 "편집 포함 PDF 저장".</summary>
public partial class MainWindow
{
    private bool _savingEdits;
    private bool _updatingEditBar;

    private void InitEdit()
    {
        Pages.ToolChanged += (_, _) => UpdateEditBar();
        foreach (var (name, hex) in MarkStyle.Presets)
        {
            var swatch = new ToggleButton
            {
                Style = (Style)FindResource("EditToggle"), ToolTip = name, Tag = hex, MinWidth = 30, Padding = new Thickness(6, 4, 6, 4),
                Content = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(MarkPainter.ColorOf(hex)) },
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, name);
            ((System.Windows.Shapes.Ellipse)swatch.Content).StrokeThickness = 1;
            ((System.Windows.Shapes.Ellipse)swatch.Content).SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            swatch.Click += Color_Click;
            ColorStrip.Children.Add(swatch);
        }
        UpdateEditBar();
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => ToggleEditBar();

    private void ToggleEditBar()
    {
        if (EditBar.Visibility == Visibility.Visible) { CloseEditBar(); return; }
        if (_doc == null || _fullScreen) return;
        EditBar.Visibility = Visibility.Visible;
        if (Pages.Tool == EditTool.None) Pages.Tool = EditTool.Pen;
        UpdateEditBar();
        Pages.Focus();
    }

    private void CloseEditBar()
    {
        Pages.Tool = EditTool.None;
        EditBar.Visibility = Visibility.Collapsed;
        FocusContent();
    }

    private void EditClose_Click(object sender, RoutedEventArgs e) => CloseEditBar();

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: EditTool tool } button) return;
        Pages.Tool = button.IsChecked == true ? tool : EditTool.None;
        UpdateEditBar();
        Pages.Focus();
    }

    private void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string color }) return;
        if (Pages.Tool == EditTool.Highlighter) Pages.HighlighterColor = color;
        else
        {
            Pages.PenColor = color;
            if (Pages.Tool != EditTool.Pen) Pages.Tool = EditTool.Pen;
        }
        UpdateEditBar();
        Pages.Focus();
    }

    private void Width_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingEditBar || Pages == null) return;
        int width = (int)Math.Round(e.NewValue);
        if (Pages.Tool == EditTool.Highlighter) Pages.HighlighterWidth = width;
        else Pages.PenWidth = width;
        WidthText.Text = $"{width}px";
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Pages.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Pages.Redo();
    private async void SaveEdited_Click(object sender, RoutedEventArgs e) => await SaveEditedPdfAsync();

    /// <summary>고른 도구·색·굵기와 실행 취소 가능 여부를 막대에 보인다.</summary>
    private void UpdateEditBar()
    {
        _updatingEditBar = true;
        foreach (var button in ToolStrip.Children.OfType<ToggleButton>())
            button.IsChecked = button.Tag is EditTool tool && tool == Pages.Tool;
        bool highlighter = Pages.Tool == EditTool.Highlighter;
        string color = highlighter ? Pages.HighlighterColor : Pages.PenColor;
        foreach (var swatch in ColorStrip.Children.OfType<ToggleButton>())
            swatch.IsChecked = Pages.Tool is EditTool.Pen or EditTool.Highlighter && (string)swatch.Tag == color;
        int width = highlighter ? Pages.HighlighterWidth : Pages.PenWidth;
        WidthSlider.Value = width;
        WidthText.Text = $"{width}px";
        WidthSlider.IsEnabled = Pages.Tool is EditTool.Pen or EditTool.Highlighter;
        UndoButton.IsEnabled = Pages.CanUndo;
        RedoButton.IsEnabled = Pages.CanRedo;
        _updatingEditBar = false;
    }

    /// <summary>Ctrl+E·Ctrl+S·Ctrl+Z·Ctrl+Y, 도구를 고른 채 누른 Esc.</summary>
    private bool HandleEditKeys(KeyEventArgs e)
    {
        bool typing = e.OriginalSource is TextBox;
        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Escape && Pages.Tool != EditTool.None && !typing) { e.Handled = true; Pages.Tool = EditTool.None; return true; }
        if (MdActive) return false;
        if (mods == ModifierKeys.Control && e.Key == Key.E) { e.Handled = true; ToggleEditBar(); return true; }
        if (mods == ModifierKeys.Control && e.Key == Key.S) { e.Handled = true; _ = SaveEditedPdfAsync(); return true; }
        if (typing || _doc == null) return false;
        if (mods == ModifierKeys.Control && e.Key == Key.Z) { e.Handled = true; Pages.Undo(); return true; }
        if ((mods == ModifierKeys.Control && e.Key == Key.Y) || (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z))
        {
            e.Handled = true;
            Pages.Redo();
            return true;
        }
        return false;
    }

    // ---------- 편집 포함 PDF 저장 ----------

    private async Task SaveEditedPdfAsync()
    {
        if (_savingEdits || _exporting || _printing != null || _tabs.Active is not { Doc: not null } tab) return;
        Pages.CancelRegionCapture();
        string original = tab.SourcePath ?? tab.Path;
        var dlg = new SaveFileDialog
        {
            Title = "편집 포함 PDF 저장",
            Filter = "PDF 문서 (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(original) + (tab.SourcePath == null ? "-편집.pdf" : ".pdf"),
            InitialDirectory = Path.GetDirectoryName(original) ?? "",
        };
        if (dlg.ShowDialog(this) != true || !ReferenceEquals(_tabs.Active, tab)) return;

        string target = Path.GetFullPath(dlg.FileName);
        bool overwrite = string.Equals(target, tab.Path, StringComparison.OrdinalIgnoreCase);
        if (!overwrite && _tabs.FindByPath(target) != null)
        {
            MessageBox.Show(this, "다른 탭에서 열어 둔 파일에는 저장할 수 없어요. 그 탭을 닫거나 다른 이름을 골라 주세요.", Title);
            return;
        }
        if (overwrite)
        {
            var answer = MessageBox.Show(this,
                "원본 파일에 손글씨와 문구 편집을 넣어 덮어쓸까요?\n\n" +
                "• 덮어쓰면 되돌릴 수 없어요. 원본을 남기려면 다른 이름으로 저장하세요.\n" +
                "• 전자 서명이 있는 문서는 서명이 무효가 돼요.\n" +
                "• 덮어 가린 원래 글자는 파일 안에 남아 있어요.",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }
        await SaveEditedToAsync(tab, target);
    }

    /// <summary>
    /// 편집 내용을 target 에 저장한다. 원본을 덮어쓰면 손글씨·문구 편집은 파일에 들어갔으므로 저장 파일에서 빼고 다시 연다.
    /// 글자 형광펜과 메모는 계속 고칠 수 있게 저장 파일에 남긴다(원본에는 굽지 않는다).
    /// </summary>
    internal async Task<bool> SaveEditedToAsync(DocTab tab, string target)
    {
        bool overwrite = string.Equals(target, tab.Path, StringComparison.OrdinalIgnoreCase);
        var marks = ReferenceEquals(_tabs.Active, tab) ? Pages.Marks : tab.Marks;
        var written = overwrite ? marks with { Annotations = [] } : marks;
        if (overwrite && !marks.HasEdits) { Toast.Show("파일에 넣을 손글씨나 문구 편집이 없어요", false); return false; }

        _savingEdits = true;
        MainDock.IsEnabled = false;
        ShowBusy("PDF 를 저장하는 중…");
        int page = Math.Max(0, ReferenceEquals(_tabs.Active, tab) ? Pages.CurrentPage : tab.Page);
        bool closed = false;
        try
        {
            await PdfEditExporter.ExportAsync(_queue, tab.Path, target, written, includeHighlights: !overwrite,
                beforeReplace: overwrite ? () => Dispatcher.InvokeAsync(() => { CloseTab(tab); closed = true; }).Task : null);
            if (overwrite) _annotationStore.SaveMarks(target, new PageMarks(marks.Annotations, [], []));
            Toast.Show("PDF 로 저장했어요", true);
            return true;
        }
        catch (Exception ex) when (ex is PdfExportException or PdfException or IOException or UnauthorizedAccessException
            or ObjectDisposedException or OutOfMemoryException)
        {
            Toast.Show("저장하지 못했어요", false);
            if (!App.IsCapturing) MessageBox.Show(this, $"PDF 를 저장하지 못했어요.\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        finally
        {
            HideBusy();
            MainDock.IsEnabled = true;
            _savingEdits = false;
            if (closed) await OpenFileAsync(target, page);
        }
    }
}
