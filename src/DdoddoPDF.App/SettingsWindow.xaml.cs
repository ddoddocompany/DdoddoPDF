using System.Windows;
using DdoddoPDF.Core;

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
        };
        if (!App.TrySaveSettings(next))
            MessageBox.Show(this, "설정을 파일에 저장하지 못했습니다. 이번 실행 동안만 적용됩니다.", "또또PDF리더", MessageBoxButton.OK, MessageBoxImage.Information);
        ThemeManager.Apply(next.Theme);
        Saved = true;
        DialogResult = true;
    }
}
