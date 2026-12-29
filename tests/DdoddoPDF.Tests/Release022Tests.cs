using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

/// <summary>픽셀 버퍼 풀은 프로세스에 하나라, 모아 둔 양을 검사하는 시험은 다른 시험과 함께 돌리지 않는다.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PixelBufferPoolCollection
{
    public const string Name = "PixelBufferPool";
}

/// <summary>v0.2.2: 그림 캐시(바이트 예산 LRU), 픽셀 버퍼 재사용, 전체 찾기의 낮은 우선순위.</summary>
[Collection(PixelBufferPoolCollection.Name)]
public sealed class Release022Tests
{
    // ---------- ByteBudgetLruCache ----------

    [Fact]
    public void Cache_EvictsLeastRecentlyUsed_WhenOverBudget()
    {
        var cache = new ByteBudgetLruCache<int, string>(100);
        cache.Put(1, "a", 40);
        cache.Put(2, "b", 40);

        cache.Put(3, "c", 40);              // 120 > 100: 가장 오래된 1 이 나간다

        Assert.False(cache.Contains(1));
        Assert.True(cache.Contains(2));
        Assert.True(cache.Contains(3));
        Assert.Equal(80, cache.TotalBytes);
    }

    [Fact]
    public void Cache_TryGet_PromotesEntry()
    {
        var cache = new ByteBudgetLruCache<int, string>(100);
        cache.Put(1, "a", 40);
        cache.Put(2, "b", 40);
        Assert.True(cache.TryGet(1, out var v));
        Assert.Equal("a", v);

        cache.Put(3, "c", 40);              // 1 을 방금 썼으니 2 가 나간다

        Assert.True(cache.Contains(1));
        Assert.False(cache.Contains(2));
    }

    [Fact]
    public void Cache_Put_SameKeyReplacesAndRecountsBytes()
    {
        var cache = new ByteBudgetLruCache<int, string>(100);
        cache.Put(1, "a", 40);

        cache.Put(1, "b", 70);

        Assert.Equal(1, cache.Count);
        Assert.Equal(70, cache.TotalBytes);
        Assert.True(cache.TryGet(1, out var v));
        Assert.Equal("b", v);
    }

    [Fact]
    public void Cache_RejectsEntryLargerThanBudget_AndKeepsOthers()
    {
        var cache = new ByteBudgetLruCache<int, string>(100);
        cache.Put(1, "a", 40);

        Assert.False(cache.Put(2, "huge", 101));

        Assert.True(cache.Contains(1));
        Assert.False(cache.Contains(2));
        Assert.Equal(40, cache.TotalBytes);
    }

    [Fact]
    public void Cache_RemoveWhere_ClearAndEvictCallback()
    {
        var evicted = new List<int>();
        var cache = new ByteBudgetLruCache<int, string>(1000, (k, _) => evicted.Add(k));
        for (int i = 0; i < 5; i++) cache.Put(i, i.ToString(), 10);

        int removed = cache.RemoveWhere(k => k % 2 == 0);

        Assert.Equal(3, removed);
        Assert.Equal([1, 3], cache.Keys);
        Assert.Equal(20, cache.TotalBytes);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.TotalBytes);
        Assert.Equal(5, evicted.Count);
    }

    [Fact]
    public void Cache_SetBudget_TrimsImmediately()
    {
        var cache = new ByteBudgetLruCache<int, string>(100);
        cache.Put(1, "a", 40);
        cache.Put(2, "b", 40);

        cache.SetBudget(50);

        Assert.Equal([2], cache.Keys);
    }

    [Fact]
    public void Cache_DefaultBudgetForPageImages_Is192MB()
    {
        // 화면 쪽은 192MB 예산으로 시작한다. 8000x8000 한 장(256MB)은 예산보다 커서 넣지 않는다.
        var cache = new ByteBudgetLruCache<int, object>(192L * 1024 * 1024);
        Assert.False(cache.Put(0, new object(), 8000L * 8000 * 4));
        Assert.True(cache.Put(1, new object(), 2000L * 2800 * 4));
    }

    // ---------- 픽셀 버퍼 재사용 ----------

    [Fact]
    public void PixelBufferPool_ReusesReturnedBuffer()
    {
        PixelBufferPool.Clear();
        var a = PixelBufferPool.Rent(1_000_000);
        PixelBufferPool.Return(a);

        var b = PixelBufferPool.Rent(900_000);

        Assert.Same(a, b);
        Assert.Equal(0, PixelBufferPool.RetainedBytes);
    }

    [Fact]
    public void PixelBufferPool_DoesNotHandOutMuchBiggerBufferForSmallRequest()
    {
        PixelBufferPool.Clear();
        var big = PixelBufferPool.Rent(8_000_000);
        PixelBufferPool.Return(big);

        var small = PixelBufferPool.Rent(1_000_000);

        Assert.NotSame(big, small);
        Assert.Equal(1_000_000, small.Length);
        PixelBufferPool.Clear();
    }

    [Fact]
    public void PixelBufferPool_CapsRetainedBytes()
    {
        PixelBufferPool.Clear();
        var buffers = Enumerable.Range(0, 8).Select(_ => PixelBufferPool.Rent(30_000_000)).ToList();
        foreach (var b in buffers) PixelBufferPool.Return(b);

        Assert.True(PixelBufferPool.RetainedBytes <= PixelBufferPool.MaxRetainedBytes);
        PixelBufferPool.Clear();
        Assert.Equal(0, PixelBufferPool.RetainedBytes);
    }

    [Fact]
    public void PixelBufferPool_IgnoresDoubleReturn()
    {
        PixelBufferPool.Clear();
        var a = PixelBufferPool.Rent(1_000_000);
        PixelBufferPool.Return(a);
        PixelBufferPool.Return(a);

        Assert.Equal(a.Length, PixelBufferPool.RetainedBytes);
        PixelBufferPool.Clear();
    }

    [Fact]
    public async Task Render_DisposedBitmapBufferIsReusedAndNextRenderIsClean()
    {
        PixelBufferPool.Clear();
        string path = SamplePdf.WriteTemp(SamplePdf.Create((300, 300)));
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, path);

        var first = await doc.RenderPageAsync(0, 600, 600);
        byte[] firstPixels = first.Pixels;
        byte[] firstCopy = firstPixels.AsSpan(0, first.ByteCount).ToArray();
        first.Dispose();
        first.Dispose();                                   // 두 번 불러도 안전
        Assert.Throws<ObjectDisposedException>(() => first.Pixels);

        var second = await doc.RenderPageAsync(0, 600, 600);

        Assert.Same(firstPixels, second.Pixels);           // 같은 버퍼를 다시 썼다
        Assert.Equal(firstCopy, second.Pixels.AsSpan(0, second.ByteCount).ToArray());   // 내용은 새로 그린 결과와 같다
        second.Dispose();
        PixelBufferPool.Clear();
    }

    [Fact]
    public async Task Render_UndisposedBitmapIsNeverRecycled()
    {
        PixelBufferPool.Clear();
        using var doc = await PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.Create((300, 300))));

        var a = await doc.RenderPageAsync(0, 600, 600);
        var b = await doc.RenderPageAsync(0, 600, 600);

        Assert.NotSame(a.Pixels, b.Pixels);
    }

    // ---------- 전체 찾기는 낮은 우선순위 ----------

    [Fact]
    public async Task FindOnPage_LowPriority_RunsAfterNormalWork()
    {
        var queue = RenderQueue.Shared;
        using var doc = await PdfDocument.OpenAsync(queue, SamplePdf.WriteTemp(SamplePdf.CreateText("hello world", "second page hello")));

        using var blockerStarted = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        using var normalStarted = new ManualResetEventSlim();
        using var releaseNormal = new ManualResetEventSlim();

        // 렌더 스레드를 잠깐 붙잡아 두고, 그동안 낮은 우선순위 찾기 → 보통 일 순서로 넣는다.
        var blocker = queue.Run(() => { blockerStarted.Set(); releaseBlocker.Wait(5000); });
        Assert.True(blockerStarted.Wait(5000));
        var find = doc.FindOnPageAsync(0, "hello", false, lowPriority: true);
        var normal = queue.Run(() => { normalStarted.Set(); releaseNormal.Wait(5000); });

        releaseBlocker.Set();
        Assert.True(normalStarted.Wait(5000));             // 보통 일이 먼저 시작했다
        Assert.False(find.IsCompleted);                    // 렌더 스레드가 보통 일에 묶여 있어 찾기는 아직이다
        releaseNormal.Set();

        var matches = await find;
        await normal;
        await blocker;
        Assert.Single(matches);
    }

    [Fact]
    public async Task FindOnPage_DefaultPriority_StaysFifoWithNormalWork()
    {
        var queue = RenderQueue.Shared;
        using var doc = await PdfDocument.OpenAsync(queue, SamplePdf.WriteTemp(SamplePdf.CreateText("hello world")));
        using var blockerStarted = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        var blocker = queue.Run(() => { blockerStarted.Set(); releaseBlocker.Wait(5000); });
        Assert.True(blockerStarted.Wait(5000));

        var find = doc.FindOnPageAsync(0, "hello", false);   // 기본은 보통 우선순위
        releaseBlocker.Set();

        Assert.Single(await find);
        await blocker;
    }

    [Fact]
    public void FindWholeDocument_IsQueuedAsLowPriority()
    {
        // 앱의 전체 찾기가 낮은 우선순위로 들어가는지 소스에서 확인한다.
        string source = File.ReadAllText(Path.Combine(AppSource(), "MainWindow.Find.cs"));
        Assert.Contains("FindOnPageAsync(p, query, matchCase, lowPriority: true)", source);
    }

    // ---------- 앱 소스 점검(화면 요소는 시험에서 직접 만들 수 없는 부분) ----------

    [Fact]
    public void PagesView_NoSynchronousLayoutInRelayout_AndSharedFrozenBorderBrush()
    {
        string source = File.ReadAllText(Path.Combine(AppSource(), "PagesView.cs"));
        int start = source.IndexOf("private void Relayout(bool keepAnchor)", StringComparison.Ordinal);
        int end = source.IndexOf("private void FinishLayout()", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        string relayout = source[start..end];

        Assert.DoesNotContain("UpdateLayout()", relayout);
        Assert.Contains("DispatcherPriority.Render", relayout);
        Assert.Contains("static readonly Brush FrameBorderBrush", source);
        Assert.DoesNotContain("new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8))", source.Replace("CreateFrozenBrush(Color.FromRgb(0xC8, 0xC8, 0xC8))", ""));
        Assert.Contains("192L * 1024 * 1024", source);
    }

    private static string AppSource([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "DdoddoPDF.App"));
}
