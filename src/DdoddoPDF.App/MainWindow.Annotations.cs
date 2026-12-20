using System.IO;
using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>형광펜·메모의 저장과 복원. PDF 마다 <c>%LOCALAPPDATA%\DdoddoPDF\annotations</c> 아래에 따로 둔다.</summary>
public partial class MainWindow
{
    private readonly PdfAnnotationStore _annotationStore = new();
    private bool _annotationSaveWarned;

    private void InitAnnotations()
    {
        Pages.AnnotationsChanged += (_, _) =>
        {
            if (_tabs.Active is not { IsMarkdown: false } tab) return;
            tab.Annotations = Pages.Annotations.ToList();
            SaveAnnotations(tab);
        };
    }

    private IReadOnlyList<PdfAnnotation> LoadAnnotations(string path)
    {
        try { return _annotationStore.Load(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return []; }
    }

    private void SaveAnnotations(DocTab tab)
    {
        try { _annotationStore.Save(tab.Path, tab.Annotations); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // 저장하지 못해도 화면에는 그대로 남는다. 안내는 한 번만 한다.
            if (_annotationSaveWarned) return;
            _annotationSaveWarned = true;
            MessageBox.Show(this, $"형광펜과 메모를 저장하지 못했어요. 이 창을 닫으면 사라질 수 있어요.\n{ex.Message}", Title,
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
