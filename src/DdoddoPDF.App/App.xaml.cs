using System.IO;
using System.Windows;
using DdoddoPDF.Core;

namespace DdoddoPDF.App;

public partial class App : Application
{
    internal static AppSettingsStore SettingsStore { get; } = new();

    /// <summary>지금 적용 중인 설정. 설정 창에서 저장하면 바뀐다.</summary>
    internal static AppSettings Settings { get; set; } = new();

    /// <summary>화면 촬영 모드. 설정·최근 파일을 읽지도 남기지도 않는다.</summary>
    internal static bool IsCapturing => CaptureOutputPath != null;
    internal static string? CaptureOutputPath { get; private set; }
    internal static string? CaptureDocumentPath { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!CaptureScreenshotArguments.TryParse(e.Args, out var output, out var document))
        {
            Console.Error.WriteLine($"Usage: DdoddoPDF.exe {CaptureScreenshotArguments.Option} <out.png> [document]");
            Shutdown(2);
            return;
        }
        CaptureOutputPath = output;
        CaptureDocumentPath = document;
        // 화면 점검용: 촬영할 때만 테마(light·dark)와 장면을 환경 변수로 고를 수 있다. 평소 실행에는 쓰지 않는다.
        var captureTheme = string.Equals(Environment.GetEnvironmentVariable("DDODDOPDF_CAPTURE_THEME"), "light", StringComparison.OrdinalIgnoreCase)
            ? AppThemeMode.Light : AppThemeMode.Dark;
        Settings = IsCapturing ? new AppSettings { Theme = captureTheme } : SettingsStore.Load();
        ThemeManager.Initialize(Settings.Theme);
        var window = new MainWindow();
        if (IsCapturing)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = window.Top = -32000;
            window.Width = 1280;
            window.Height = 820;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
        }
        window.Show();
    }

    /// <summary>설정을 파일에 저장한다. 저장하지 못해도 프로그램은 계속 쓴다.</summary>
    internal static bool TrySaveSettings(AppSettings settings)
    {
        Settings = settings;
        if (IsCapturing) return true;
        try { SettingsStore.Save(settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
