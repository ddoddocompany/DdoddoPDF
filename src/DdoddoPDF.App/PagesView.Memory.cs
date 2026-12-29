using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>창을 내리거나 한동안 손대지 않을 때 그림 메모리를 놓는다.</summary>
public sealed partial class PagesView
{
    private bool _trimmed;

    /// <summary>
    /// 화면 밖 쪽의 그림 캐시와 다시 쓰려고 모아 둔 버퍼를 놓는다. 보이는 쪽의 그림은 그대로라 깜박이지 않는다.
    /// releaseOffscreen 이면(창을 내렸을 때) 앞뒤로 미리 만든 쪽의 그림도 놓고, 다시 볼 때 그린다.
    /// </summary>
    public void TrimMemory(bool releaseOffscreen)
    {
        _cache.Clear();
        PixelBufferPool.Clear();
        if (!releaseOffscreen || _tops.Length == 0) return;
        double top = VerticalOffset, bottom = top + ViewportHeight;
        foreach (var (i, s) in _slots)
        {
            if (_tops[i] < bottom && _tops[i] + PageH(i) > top) continue;
            s.Image.Source = null;
            s.RenderedScale = s.RequestedScale = 0;
            _trimmed = true;
        }
    }

    /// <summary>놓았던 그림을 다시 그린다.</summary>
    public void RefreshVisible()
    {
        if (_doc == null) return;
        _trimmed = false;
        RequestRenders();
    }
}
