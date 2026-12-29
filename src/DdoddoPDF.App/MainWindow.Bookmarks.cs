using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>사용자 책갈피: 왼쪽 패널의 책갈피 탭, Ctrl+B, 저장과 복원.</summary>
public partial class MainWindow
{
    private readonly PdfBookmarkStore _bookmarkStore = new();
    private bool _bookmarkSaveWarned;

    internal sealed record BookmarkItem(PdfBookmark Mark)
    {
        public string Title => Mark.Title;
        public string PageText => $"{Mark.Page + 1}쪽 · {Mark.CreatedUtc.ToLocalTime():yyyy-MM-dd}";
    }

    private IReadOnlyList<PdfBookmark> LoadBookmarks(string path)
    {
        try { return _bookmarkStore.Load(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return []; }
    }

    private void SaveBookmarks(DocTab tab)
    {
        if (App.IsCapturing) return;
        try { _bookmarkStore.Save(tab.Path, tab.Bookmarks); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // 저장하지 못해도 화면에는 그대로 남는다. 안내는 한 번만 한다.
            if (_bookmarkSaveWarned) return;
            _bookmarkSaveWarned = true;
            MessageBox.Show(this, $"책갈피를 저장하지 못했어요. 이 창을 닫으면 사라질 수 있어요.\n{ex.Message}", Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SetBookmarks(DocTab tab, IReadOnlyList<PdfBookmark> bookmarks)
    {
        tab.Bookmarks = bookmarks;
        SaveBookmarks(tab);
        if (ReferenceEquals(tab, _tabs.Active)) RefreshBookmarks();
    }

    /// <summary>목록과 "이 쪽 책갈피" 단추를 지금 탭·쪽에 맞춘다.</summary>
    private void RefreshBookmarks()
    {
        var tab = _tabs.Active;
        int count = Pages.PageCount;
        // 파일이 바뀌어 쪽이 줄었으면 없는 쪽의 책갈피는 감추기만 한다(지우지 않는다).
        var items = tab == null ? [] : tab.Bookmarks.Where(b => b.Page < count).Select(b => new BookmarkItem(b)).ToList();
        if (BookmarkList.ItemsSource is not IEnumerable<BookmarkItem> old || !old.SequenceEqual(items))
            BookmarkList.ItemsSource = items;
        BookmarkEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateBookmarkButton();
    }

    private void UpdateBookmarkButton()
    {
        int page = Pages.CurrentPage;
        bool has = IsBookmarked(page);
        BookmarkToggleButton.IsEnabled = _doc != null && page >= 0;
        BookmarkToggleText.Text = _doc == null || page < 0 ? "책갈피 추가 (Ctrl+B)"
            : has ? $"{page + 1}쪽 책갈피 빼기 (Ctrl+B)" : $"{page + 1}쪽 책갈피 추가 (Ctrl+B)";
    }

    private bool IsBookmarked(int page) => _tabs.Active?.Bookmarks.Any(b => b.Page == page) == true;

    /// <summary>Ctrl+B: 지금 쪽 책갈피를 넣거나 뺀다.</summary>
    private void ToggleBookmark()
    {
        if (_tabs.Active is not { IsMarkdown: false } tab || Pages.CurrentPage < 0) return;
        int page = Pages.CurrentPage;
        bool had = IsBookmarked(page);
        SetBookmarks(tab, PdfBookmarkStore.Toggle(tab.Bookmarks, page));
        Toast.Show(had ? $"{page + 1}쪽 책갈피를 뺐어요" : $"{page + 1}쪽에 책갈피를 꽂았어요", true);
    }

    private void BookmarkToggle_Click(object sender, RoutedEventArgs e) => ToggleBookmark();

    private void GoToBookmark(BookmarkItem item) => Pages.GoToPage(item.Mark.Page);

    private void RemoveBookmark(BookmarkItem item)
    {
        if (_tabs.Active is { IsMarkdown: false } tab) SetBookmarks(tab, PdfBookmarkStore.Remove(tab.Bookmarks, item.Mark.Page));
    }

    private void RenameBookmark(BookmarkItem item)
    {
        if (_tabs.Active is not { IsMarkdown: false } tab) return;
        var dlg = new BookmarkDialog(item.Mark.Page, item.Mark.Title) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        SetBookmarks(tab, PdfBookmarkStore.Rename(tab.Bookmarks, item.Mark.Page, dlg.BookmarkTitle));
    }

    private static BookmarkItem? BookmarkOf(object sender) => (sender as FrameworkElement)?.DataContext as BookmarkItem;

    private void Bookmark_Click(object sender, MouseButtonEventArgs e)
    {
        if (BookmarkOf(sender) is { } item) GoToBookmark(item);
    }

    private void BookmarkRename_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkOf(sender) is { } item) RenameBookmark(item);
    }

    private void BookmarkDelete_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkOf(sender) is { } item) RemoveBookmark(item);
    }

    private void BookmarkList_KeyDown(object sender, KeyEventArgs e)
    {
        if (BookmarkList.SelectedItem is not BookmarkItem item || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Enter) GoToBookmark(item);
        else if (e.Key == Key.Delete) RemoveBookmark(item);
        else if (e.Key == Key.F2) RenameBookmark(item);
        else return;
        e.Handled = true;
    }

    private void BookmarkMenuRename_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkOfMenu(sender) is { } item) RenameBookmark(item);
    }

    private void BookmarkMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkOfMenu(sender) is { } item) RemoveBookmark(item);
    }

    private static BookmarkItem? BookmarkOfMenu(object sender)
        => sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: BookmarkItem item } } } ? item : null;
}
