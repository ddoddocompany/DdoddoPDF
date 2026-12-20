using System.IO;
using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

public partial class App : Application
{
    internal static AppSettingsStore SettingsStore { get; } = new();

    /// <summary>지금 적용 중인 설정. 설정 창에서 저장하면 바뀐다.</summary>
    internal static AppSettings Settings { get; set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Settings = SettingsStore.Load();
        ThemeManager.Initialize(Settings.Theme);
        new MainWindow().Show();
    }

    /// <summary>설정을 파일에 저장한다. 저장하지 못해도 프로그램은 계속 쓴다.</summary>
    internal static bool TrySaveSettings(AppSettings settings)
    {
        Settings = settings;
        try { SettingsStore.Save(settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
