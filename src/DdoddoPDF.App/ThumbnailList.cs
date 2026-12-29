using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>왼쪽 미리보기 패널. 화면에 보이는 항목만 만들고 그림은 낮은 우선순위로 그린다.</summary>
public sealed class ThumbnailList : ListBox
{
    private const double ThumbWidth = 150;
    private const int CacheLimit = 200;          // 그림을 들고 있는 최대 쪽 수

    private sealed class Item : INotifyPropertyChanged
    {
        private ImageSource? _source;
        public required int Index { get; init; }
        public required double Width { get; init; }
        public required double Height { get; init; }
        public string Number => (Index + 1).ToString();
        public ImageSource? Source
        {
            get => _source;
            set { _source = value; PropertyChanged?.Invoke(this, new(nameof(Source))); }
        }
        public volatile bool Wanted;             // 렌더 스레드에서 읽는다
        public bool Loading;
        public LinkedListNode<Item>? CacheNode;  // 캐시 목록에서의 자리(없으면 null)
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static readonly Brush FrameBorderBrush = CreateFrozenBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private PdfDocument? _doc;
    private readonly LinkedList<Item> _cached = new();     // 앞쪽이 가장 오래 안 본 것
    private bool _syncing;

    public event Action<int>? PageChosen;

    public ThumbnailList()
    {
        HorizontalContentAlignment = HorizontalAlignment.Center;
        BorderThickness = new Thickness(0);
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Ink");
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        ItemTemplate = BuildTemplate();
        SelectionChanged += (_, _) =>
        {
            if (!_syncing && SelectedIndex >= 0) PageChosen?.Invoke(SelectedIndex);
        };
        // 목차 탭에 있다가 돌아오면 지금 쪽이 보이게 한다.
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && SelectedItem != null) Dispatcher.BeginInvoke(() => { if (SelectedItem != null) ScrollIntoView(SelectedItem); });
        };
    }

    private DataTemplate BuildTemplate()
    {
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetBinding(Image.SourceProperty, new Binding(nameof(Item.Source)));
        image.SetValue(Image.StretchProperty, Stretch.Fill);

        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Brushes.White);
        frame.SetValue(Border.BorderBrushProperty, FrameBorderBrush);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(0.5));
        frame.SetBinding(WidthProperty, new Binding(nameof(Item.Width)));
        frame.SetBinding(HeightProperty, new Binding(nameof(Item.Height)));
        frame.AppendChild(image);

        var number = new FrameworkElementFactory(typeof(TextBlock));
        number.SetBinding(TextBlock.TextProperty, new Binding(nameof(Item.Number)));
        number.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        number.SetValue(MarginProperty, new Thickness(0, 2, 0, 0));

        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(MarginProperty, new Thickness(0, 5, 0, 3));
        panel.AppendChild(frame);
        panel.AppendChild(number);
        panel.AddHandler(LoadedEvent, new RoutedEventHandler((s, _) => Show(((FrameworkElement)s).DataContext as Item)));
        panel.AddHandler(UnloadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (((FrameworkElement)s).DataContext is Item i) i.Wanted = false;
        }));
        return new DataTemplate { VisualTree = panel };
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        Show(item as Item);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (item is Item i) i.Wanted = false;
        base.ClearContainerForItemOverride(element, item);
    }

    public void SetDocument(PdfDocument? doc)
    {
        _syncing = true;
        foreach (var i in (ItemsSource as IEnumerable<Item>) ?? []) i.Wanted = false;
        _doc = doc;
        _cached.Clear();
        foreach (var i in (ItemsSource as IEnumerable<Item>) ?? []) i.CacheNode = null;
        ItemsSource = doc == null ? null : doc.PageSizes.Select((s, i) => new Item
        {
            Index = i,
            Width = ThumbWidth,
            Height = Math.Clamp(ThumbWidth * s.Height / s.Width, 20, ThumbWidth * 3),
        }).ToList();
        _syncing = false;
    }

    /// <summary>본문에서 쪽이 바뀌면 선택 표시를 따라간다.</summary>
    public void SetCurrentPage(int index)
    {
        if (index < 0 || index >= Items.Count || SelectedIndex == index) return;
        _syncing = true;
        SelectedIndex = index;
        if (IsVisible) ScrollIntoView(Items[index]);
        _syncing = false;
    }

    private async void Show(Item? item)
    {
        var doc = _doc;
        if (item == null || doc == null) return;
        item.Wanted = true;
        if (item.Source != null)
        {
            Touch(item);                         // 다시 본 쪽은 가장 최근으로 올려 먼저 버려지지 않게 한다
            return;
        }
        if (item.Loading) return;
        item.Loading = true;
        try
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int pw = Math.Max(1, (int)Math.Round(item.Width * dpi));
            int ph = Math.Max(1, (int)Math.Round(item.Height * dpi));
            var bmp = await doc.RenderPageAsync(item.Index, pw, ph, () => item.Wanted, lowPriority: true);
            if (bmp == null || _doc != doc) return;
            BitmapSource src;
            try { src = BitmapSource.Create(pw, ph, 96 * dpi, 96 * dpi, PixelFormats.Bgr32, null, bmp.Pixels, bmp.Stride); }
            finally { bmp.Dispose(); }
            src.Freeze();
            item.Source = src;
            item.CacheNode = _cached.AddLast(item);
            while (_cached.Count > CacheLimit)
            {
                var oldest = _cached.First!.Value;
                oldest.Source = null;
                oldest.CacheNode = null;
                _cached.RemoveFirst();
            }
        }
        catch { /* 그리지 못한 쪽은 흰 칸으로 둔다 */ }
        finally { item.Loading = false; }
    }

    /// <summary>그림을 들고 있는 쪽 수(시험·점검용).</summary>
    internal int CachedCount => _cached.Count;

    /// <summary>화면에 없는 쪽의 미리보기 그림을 놓는다. 다시 보면 그린다.</summary>
    public void TrimMemory()
    {
        for (var node = _cached.First; node != null;)
        {
            var next = node.Next;
            if (!node.Value.Wanted)
            {
                node.Value.Source = null;
                node.Value.CacheNode = null;
                _cached.Remove(node);
            }
            node = next;
        }
    }

    private void Touch(Item item)
    {
        if (item.CacheNode is not { List: not null } node || !ReferenceEquals(node.List, _cached) || ReferenceEquals(_cached.Last, node)) return;
        _cached.Remove(node);
        _cached.AddLast(node);
    }
}
