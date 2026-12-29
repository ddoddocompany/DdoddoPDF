using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>찾기 막대와 복사.</summary>
public partial class MainWindow
{
    private readonly List<SearchMatch> _found = [];
    private int _foundIndex = -1;
    private int _findVersion;
    private bool _finding;
    private string? _findDone;          // 마지막으로 찾기를 시작한 말(대소문자 선택 포함)
    private DispatcherTimer? _findDelay;

    private bool FindOpen => FindBar.Visibility == Visibility.Visible;
    private int _mdFoundCount;          // 마크다운 탭에서 찾은 개수

    private int FoundCount => MdActive ? _mdFoundCount : _found.Count;

    /// <summary>찾기·복사 단축키. 처리했으면 true.</summary>
    private bool HandleTextKeys(KeyEventArgs e)
    {
        var mod = Keyboard.Modifiers;
        if (mod == ModifierKeys.Control && e.Key == Key.F) OpenFind();
        else if (e.Key == Key.F3 && mod is ModifierKeys.None or ModifierKeys.Shift) StepFind(mod == ModifierKeys.Shift ? -1 : +1);
        else if (e.Key == Key.Escape && FindOpen && e.OriginalSource != PageBox) CloseFind();
        else if (mod == ModifierKeys.Control && e.Key == Key.C && e.OriginalSource is not TextBox && Pages.HasSelection) _ = CopyAsync();
        else return false;
        e.Handled = true;
        return true;
    }

    private async Task CopyAsync()
    {
        try
        {
            string text = await Pages.GetSelectedTextAsync();
            if (text.Length > 0) Clipboard.SetDataObject(text, true);
        }
        catch (Exception ex) when (ex is ExternalException or PdfException or ObjectDisposedException)
        {
            MessageBox.Show(this, "복사하지 못했어요. 잠시 뒤에 다시 해 주세요.", Title);
        }
    }

    private void Find_Click(object sender, RoutedEventArgs e) => OpenFind();

    private void OpenFind()
    {
        if (_doc == null && !MdActive) return;
        FindBar.Visibility = Visibility.Visible;
        FindBar.UpdateLayout();
        FindBox.Focus();
        FindBox.SelectAll();
        if (_findDone == null && FindBox.Text.Length > 0) _ = FindAsync();
    }

    private void CloseFind()
    {
        _findDelay?.Stop();
        _findVersion++;
        _finding = false;
        _findDone = null;
        _found.Clear();
        _foundIndex = -1;
        _mdFoundCount = 0;
        Pages.SetMatches([], null);
        foreach (var t in _tabs.Items) t.Viewer?.ClearFind();
        FindCount.Text = "";
        if (!FindOpen) return;
        FindBar.Visibility = Visibility.Collapsed;
        FocusContent();
    }

    private void FindClose_Click(object sender, RoutedEventArgs e) => CloseFind();
    private void FindPrev_Click(object sender, RoutedEventArgs e) => StepFind(-1);
    private void FindNext_Click(object sender, RoutedEventArgs e) => StepFind(+1);
    private void FindCase_Click(object sender, RoutedEventArgs e) => _ = FindAsync();

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // 입력이 0.3초 멈추면 찾는다.
        if (_findDelay == null)
        {
            _findDelay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _findDelay.Tick += (_, _) =>
            {
                _findDelay.Stop();
                if (_findDone != FindKey()) _ = FindAsync();
            };
        }
        _findDelay.Stop();
        _findDelay.Start();
    }

    private void FindBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        StepFind(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : +1);
    }

    private void StepFind(int dir)
    {
        if (_doc == null && !MdActive) return;
        if (!FindOpen) { OpenFind(); return; }
        // 아직 찾기 전이면(입력 직후 Enter) 바로 찾는다.
        if (_findDone != FindKey()) { _findDelay?.Stop(); _ = FindAsync(); return; }
        if (FoundCount == 0) return;
        _foundIndex = _foundIndex < 0 ? 0 : (_foundIndex + dir + FoundCount) % FoundCount;
        ShowFound(scroll: true);
    }

    private string FindKey() => $"{FindCase.IsChecked == true}|{FindBox.Text}";

    /// <summary>마크다운의 찾기 강조는 색 값을 칠해 두므로, 테마가 바뀌면 다시 찾아 칠한다.</summary>
    private void RepaintMarkdownFind()
    {
        if (FindOpen && MdActive) _ = FindAsync();
    }

    /// <summary>마크다운 탭 찾기: 글자를 한꺼번에 찾으므로 기다리지 않는다.</summary>
    private void FindInMarkdown(MarkdownViewer viewer)
    {
        _findVersion++;
        _findDone = FindKey();
        _finding = false;
        _foundIndex = -1;
        _mdFoundCount = viewer.Find(FindBox.Text, FindCase.IsChecked == true);
        if (_mdFoundCount > 0) _foundIndex = 0;
        ShowFound(scroll: true);
    }

    private async Task FindAsync()
    {
        if (ActiveViewer is { } viewer)
        {
            if (FindOpen) FindInMarkdown(viewer);
            return;
        }
        var doc = _doc;
        if (doc == null || !FindOpen) return;
        int version = ++_findVersion;
        string query = FindBox.Text;
        bool matchCase = FindCase.IsChecked == true;
        _findDone = FindKey();
        _found.Clear();
        _foundIndex = -1;
        Pages.SetMatches([], null);
        _finding = query.Length > 0;
        ShowFindCount();
        if (query.Length == 0) return;

        int startPage = Math.Max(0, Pages.CurrentPage);
        try
        {
            for (int p = 0; p < doc.PageCount; p++)
            {
                // 낮은 우선순위: 큰 문서를 찾는 동안에도 보이는 쪽을 그리는 일이 밀리지 않는다.
                var matches = await doc.FindOnPageAsync(p, query, matchCase, lowPriority: true);
                if (version != _findVersion || _doc != doc) return;
                if (matches.Count == 0) continue;
                // 지금 보던 쪽부터의 첫 결과를 고른다.
                bool choose = _foundIndex < 0 && p >= startPage;
                if (choose) _foundIndex = _found.Count;
                _found.AddRange(matches);
                ShowFound(scroll: choose);
            }
        }
        catch (Exception ex) when (ex is PdfException or ObjectDisposedException) { /* 읽은 데까지만 보여 준다 */ }
        if (version != _findVersion) return;
        _finding = false;
        bool wrap = _foundIndex < 0 && _found.Count > 0;   // 뒤에는 없고 앞에만 있는 경우
        if (wrap) _foundIndex = 0;
        ShowFound(scroll: wrap);
    }

    private void ShowFound(bool scroll)
    {
        if (ActiveViewer is { } viewer)
        {
            if (scroll && _foundIndex >= 0) viewer.ShowMatch(_foundIndex);
            ShowFindCount();
            return;
        }
        var current = _foundIndex >= 0 ? _found[_foundIndex] : null;
        Pages.SetMatches(_found, current);
        if (scroll && current != null) Pages.ShowMatch(current);
        ShowFindCount();
    }

    private void ShowFindCount()
    {
        string count = FoundCount > 0 ? $"{_foundIndex + 1} / {FoundCount}" : "";
        FindCount.Text = _finding ? (count.Length > 0 ? count + " …" : "찾는 중…")
            : FindBox.Text.Length == 0 ? "" : count.Length > 0 ? count : "결과 없음";
    }
}
