using System.IO;
using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>형광펜·메모·손글씨·문구 편집의 저장과 복원. PDF 마다 <c>%LOCALAPPDATA%\DdoddoPDF\annotations</c> 아래에 따로 둔다.</summary>
public partial class MainWindow
{
    /// <summary>주석 저장소. 시험에서는 임시 폴더로 바꾼다.</summary>
    internal PdfAnnotationStore AnnotationStore { get; set; } = new();
    private bool _annotationSaveWarned;

    private void InitAnnotations()
    {
        Pages.MarksChanged += (_, _) =>
        {
            if (_tabs.Active is not { IsMarkdown: false } tab) return;
            tab.Marks = Pages.Marks;
            SaveMarks(tab);
            UpdateEditBar();
        };
    }

    private PageMarks LoadMarks(string path)
    {
        try { return AnnotationStore.LoadMarks(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return PageMarks.Empty; }
    }

    private void SaveMarks(DocTab tab)
    {
        try { AnnotationStore.SaveMarks(tab.Path, tab.Marks); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // 저장하지 못해도 화면에는 그대로 남는다. 안내는 한 번만 한다.
            if (_annotationSaveWarned) return;
            _annotationSaveWarned = true;
            MessageBox.Show(this, $"형광펜·손글씨·편집 내용을 저장하지 못했어요. 이 창을 닫으면 사라질 수 있어요.\n{ex.Message}", Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Ctrl+H: 고른 글자에 마지막으로 쓴 색(처음엔 노랑)으로 형광펜을 칠한다.</summary>
    private async void HighlightSelection()
    {
        if (_doc == null || !Pages.HasSelection) return;
        await Pages.HighlightSelectionAsync();
    }
}
