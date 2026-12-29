using System.Windows;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using Microsoft.Win32;

namespace DdoddoPDF.App;

/// <summary>설정 창. 저장하면 <see cref="App.Settings"/> 와 settings.json 에 반영한다.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        Show(App.Settings);
    }

    /// <summary>저장했으면 true.</summary>
    public bool Saved { get; private set; }

    private void Show(AppSettings s)
    {
        ReopenBox.IsChecked = s.ReopenLastDocuments;
        RememberPageBox.IsChecked = s.RememberLastPage;
        ZoomWidthRadio.IsChecked = s.DefaultZoom == DefaultZoomMode.FitWidth;
        ZoomPageRadio.IsChecked = s.DefaultZoom == DefaultZoomMode.FitPage;
        ZoomActualRadio.IsChecked = s.DefaultZoom == DefaultZoomMode.ActualSize;
        ThemeSystemRadio.IsChecked = s.Theme == AppThemeMode.System;
        ThemeLightRadio.IsChecked = s.Theme == AppThemeMode.Light;
        ThemeDarkRadio.IsChecked = s.Theme == AppThemeMode.Dark;
        ViewTwoRadio.IsChecked = s.DefaultView == DefaultViewMode.TwoPage;
        ViewOneRadio.IsChecked = s.DefaultView != DefaultViewMode.TwoPage;
        CoverBox.IsChecked = s.TwoPageShowCover;
        PrintWatchBox.IsChecked = s.PrintWatchEnabled;
        PrintFolderBox.Text = PrintDropWatcher.ResolveFolder(s.PrintWatchFolder);
    }

    private void BrowsePrintFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "PDF 인쇄 받기 폴더" };
        if (dlg.ShowDialog(this) == true) PrintFolderBox.Text = dlg.FolderName;
    }

    private void PrintGuide_Click(object sender, RoutedEventArgs e)
    {
        var guide = new PrintGuideWindow(PrintDropWatcher.ResolveFolder(PrintFolderBox.Text), PrintWatchBox.IsChecked == true) { Owner = this };
        guide.ShowDialog();
        if (guide.EnableRequested) PrintWatchBox.IsChecked = true;
    }

    /// <summary>기본 폴더는 빈 값으로 저장해 PC 마다 그 PC 의 내 문서를 쓰게 한다.</summary>
    private string PrintFolderSetting()
    {
        string text = PrintFolderBox.Text.Trim();
        return string.Equals(text, PrintDropWatcher.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : text;
    }

    private void Defaults_Click(object sender, RoutedEventArgs e) => Show(new AppSettings());

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var next = App.Settings with
        {
            ReopenLastDocuments = ReopenBox.IsChecked == true,
            RememberLastPage = RememberPageBox.IsChecked == true,
            DefaultZoom = ZoomPageRadio.IsChecked == true ? DefaultZoomMode.FitPage
                : ZoomActualRadio.IsChecked == true ? DefaultZoomMode.ActualSize : DefaultZoomMode.FitWidth,
            Theme = ThemeLightRadio.IsChecked == true ? AppThemeMode.Light
                : ThemeDarkRadio.IsChecked == true ? AppThemeMode.Dark : AppThemeMode.System,
            DefaultView = ViewTwoRadio.IsChecked == true ? DefaultViewMode.TwoPage : DefaultViewMode.Continuous,
            TwoPageShowCover = CoverBox.IsChecked == true,
            PrintWatchEnabled = PrintWatchBox.IsChecked == true,
            PrintWatchFolder = PrintFolderSetting(),
        };
        if (!App.TrySaveSettings(next))
            MessageBox.Show(this, "설정을 파일에 저장하지 못했습니다. 이번 실행 동안만 적용됩니다.", "또또PDF리더", MessageBoxButton.OK, MessageBoxImage.Information);
        ThemeManager.Apply(next.Theme);
        Saved = true;
        DialogResult = true;
    }
}
