using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

/// <summary>버전, 안내, 후원, 링크 (다른 또또 PC 프로그램과 같은 배치).</summary>
public partial class AboutWindow : Window
{
    private Storyboard? _toastStory;
    private UpdateCheckResult? _latestUpdate;

    public AboutWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        VersionText.Text = $"버전 {AppInfo.GetDisplayVersion()} · {AppInfo.Tagline}";
        UpdateNote.Text = "새 버전이 있는지 GitHub 저장소에서 확인합니다. PDF 문서는 이 PC 안에서 처리합니다.";
    }

    private void Sponsors_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.GitHubSponsorsUrl);
    private void Repo_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.RepositoryUrl);
    private void More_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.AuthorPageUrl);
    private void Report_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.BuildReportMailto(AppInfo.GetDisplayVersion()));
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        ReleaseButton.Visibility = Visibility.Collapsed;
        CheckResult.Text = "확인하는 중...";
        try
        {
            _latestUpdate = await UpdateChecker.CheckLatestAsync();
            CheckResult.Text = _latestUpdate.Status switch
            {
                UpdateStatus.UpToDate => "최신 버전을 사용하고 있습니다.",
                UpdateStatus.UpdateAvailable => $"새 버전 {_latestUpdate.LatestVersion}이 있습니다.",
                _ => "업데이트 정보를 확인할 수 없습니다. 인터넷 연결을 확인해 주세요."
            };
            ReleaseButton.Visibility = _latestUpdate.Status == UpdateStatus.UpdateAvailable
                ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            CheckButton.IsEnabled = true;
        }
    }

    private void Release_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdate?.ReleaseUrl is { } url && UpdateChecker.IsAllowedReleaseUrl(url)) OpenUrl(url);
    }

    private async void Notes_Click(object sender, RoutedEventArgs e) => await NotesWindow.ShowLatestAsync(this);

    private void License_Click(object sender, RoutedEventArgs e) =>
        OpenLocalOrUrl("LICENSE.txt", AppInfo.RepositoryUrl + "/blob/main/LICENSE.txt");

    private void Notices_Click(object sender, RoutedEventArgs e) =>
        OpenLocalOrUrl("THIRD-PARTY-NOTICES.txt", AppInfo.RepositoryUrl + "/blob/main/THIRD-PARTY-NOTICES.txt");

    private void OpenLocalOrUrl(string fileName, string fallbackUrl)
    {
        var local = Path.Combine(AppContext.BaseDirectory, fileName);
        OpenUrl(File.Exists(local) ? local : fallbackUrl);
    }

    // ---------- 공유하기: 주소를 복사하고 떠 있는 알약으로 알린다 ----------

    private void Share_Click(object sender, RoutedEventArgs e) => ShowShareToast(TryCopy(AppInfo.ShareUrl));

    /// <summary>150ms 나타남, 2초 유지, 250ms 사라짐. 다시 누르면 처음부터.</summary>
    private void ShowShareToast(bool ok)
    {
        _toastStory?.Stop(ShareToast);
        var (back, edge, text, icon) = ShareToastColors(ok, ThemeManager.IsDark);
        ShareToast.Background = new SolidColorBrush(back);
        ShareToast.BorderBrush = new SolidColorBrush(edge);
        ShareToastText.Foreground = new SolidColorBrush(text);
        ShareToastIcon.Text = ok ? "✓" : "✕";
        ShareToastIcon.Foreground = new SolidColorBrush(icon);
        ShareToastText.Text = ok ? "링크를 복사했어요" : "복사하지 못했어요";
        ShareToast.Visibility = Visibility.Visible;

        static LinearDoubleKeyFrame Key(double value, double ms) => new(value, TimeSpan.FromMilliseconds(ms));
        var story = new Storyboard();
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(Key(0, 0));
        fade.KeyFrames.Add(Key(1, 150));
        fade.KeyFrames.Add(Key(1, 2150));
        fade.KeyFrames.Add(Key(0, 2400));
        Storyboard.SetTarget(fade, ShareToast);
        Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
        var slide = new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(150));
        Storyboard.SetTarget(slide, ShareToast);
        Storyboard.SetTargetProperty(slide, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));
        story.Children.Add(fade);
        story.Children.Add(slide);
        story.Completed += (_, _) =>
        {
            if (_toastStory != story) return;   // 더 새 안내로 바뀌었다
            ShareToast.Visibility = Visibility.Collapsed;
        };
        _toastStory = story;
        story.Begin(ShareToast, true);
    }

    /// <summary>
    /// 알약·테두리·글자·표시 색. 밝은 창은 어두운 알약(#EB1F2328 / #EB9A1B24)에 흰 글자,
    /// 어두운 창은 알약이 묻히므로 밝은 알약(#EBE6EDF3 / #EBFFE1E3)에 어두운 글자.
    /// </summary>
    internal static (Color Back, Color Edge, Color Text, Color Icon) ShareToastColors(bool ok, bool darkWindow)
    {
        static Color C(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
        if (!darkWindow)
            return ok
                ? (C(0xEB, 0x1F, 0x23, 0x28), C(0x33, 0xFF, 0xFF, 0xFF), C(0xFF, 0xFF, 0xFF, 0xFF), C(0xFF, 0x4A, 0xDE, 0x80))
                : (C(0xEB, 0x9A, 0x1B, 0x24), C(0x33, 0xFF, 0xFF, 0xFF), C(0xFF, 0xFF, 0xFF, 0xFF), C(0xFF, 0xFF, 0xFF, 0xFF));
        return ok
            ? (C(0xEB, 0xE6, 0xED, 0xF3), C(0x55, 0xFF, 0xFF, 0xFF), C(0xFF, 0x1F, 0x23, 0x28), C(0xFF, 0x1A, 0x7F, 0x37))
            : (C(0xEB, 0xFF, 0xE1, 0xE3), C(0x55, 0xFF, 0xFF, 0xFF), C(0xFF, 0x5A, 0x0F, 0x16), C(0xFF, 0xCF, 0x22, 0x2E));
    }

    // 다른 프로그램이 잠깐 클립보드를 잡고 있을 수 있어 몇 번 다시 시도한다.
    private static bool TryCopy(string text)
    {
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
        }
        return false;
    }

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, "링크를 열 프로그램이 없습니다.\n" + url, "또또PDF리더", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
