using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>AI 인용: 잠시 깜빡이는 강조와, 인용 자리에 형광펜 남기기.</summary>
public sealed partial class PagesView
{
    private const int CitationTicks = 16;          // 0.3초씩, 처음 몇 번은 깜빡이고 나머지는 켜 둔다
    private const int CitationBlinkTicks = 6;

    private static readonly Brush CitationBrush = Frozen(Color.FromArgb(0x80, 0xFF, 0x7A, 0x00));

    private int _citationPage = -1;
    private IReadOnlyList<TextRect> _citationRects = [];
    private int _citationTick;
    private DispatcherTimer? _citationTimer;

    /// <summary>지금 강조 중인 인용의 쪽(0부터). 없으면 -1.</summary>
    internal int CitationPage => _citationPage;

    internal void FlashCitation(int page, IReadOnlyList<TextRect> rects)
    {
        _citationPage = page;
        _citationRects = rects;
        _citationTick = 0;
        if (_citationTimer == null)
        {
            _citationTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
            _citationTimer.Tick += (_, _) =>
            {
                if (++_citationTick >= CitationTicks) ClearCitation();
                else DrawOverlays();
            };
        }
        _citationTimer.Stop();
        _citationTimer.Start();
        DrawOverlays();
    }

    private void ClearCitation()
    {
        _citationTimer?.Stop();
        if (_citationPage < 0) return;
        _citationPage = -1;
        _citationRects = [];
        DrawOverlays();
    }

    private void DrawCitation(Canvas overlay, int page)
    {
        if (page != _citationPage || (_citationTick < CitationBlinkTicks && _citationTick % 2 == 1)) return;
        foreach (var r in _citationRects) AddBox(overlay, r.X, r.Y, r.Width, r.Height, CitationBrush);
    }

    /// <summary>
    /// 주어진 네모(포인트)에 형광펜을 더한다. 실행 취소와 저장은 다른 형광펜과 같다.
    /// true: 칠했다, false: 같은 자리에 이미 있다, null: 칠할 수 없다.
    /// </summary>
    internal bool? AddHighlightRects(int page, IReadOnlyList<TextRect> rects)
    {
        if (_doc == null || page < 0 || page >= _doc.PageSizes.Count) return null;
        var (w, h) = _doc.PageSizes[page];
        if (w <= 0 || h <= 0) return null;
        var norm = rects.Where(r => r.Width > 0 && r.Height > 0).Select(r => NormRect.FromPoints(r, w, h)).ToList();
        if (norm.Count == 0) return null;
        if (_annotations.Any(a => a.Page == page && norm.All(n => a.Rects.Any(x => Same(x, n))))) return false;
        Commit(Marks with { Annotations = [.. _annotations, PdfAnnotation.Create(page, _lastColor, null, norm)] });
        return true;

        static bool Same(NormRect a, NormRect b)
            => Math.Abs(a.X - b.X) < 0.002 && Math.Abs(a.Y - b.Y) < 0.002 && Math.Abs(a.Width - b.Width) < 0.002 && Math.Abs(a.Height - b.Height) < 0.002;
    }
}
