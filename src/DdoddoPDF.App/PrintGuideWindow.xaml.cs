using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using DdoddoPDF.App.Services;

namespace DdoddoPDF.App;

/// <summary>Microsoft Print to PDF 로 인쇄해 또또PDF리더에서 받는 방법 안내.</summary>
public partial class PrintGuideWindow : Window
{
    /// <summary>
    /// 윈도우 기본 드라이버를 다시 쓰는 프린터 추가 명령. 사용자가 직접 실행한다.
    /// 통째로 붙여 넣어도 지워지지 않게 삭제 줄은 주석으로 둔다.
    /// </summary>
    internal static string RegisterScript { get; } =
        $"Add-Printer -Name \"{PrintDropWatcher.PrinterName}\" -DriverName \"Microsoft Print To PDF\" -PortName \"PORTPROMPT:\"\r\n" +
        $"# 지울 때는 맨 앞의 # 를 빼고 실행\r\n# Remove-Printer -Name \"{PrintDropWatcher.PrinterName}\"";

    private readonly string _folder;

    public PrintGuideWindow(string folder, bool watching)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        _folder = folder;
        FolderBox.Text = folder;
        ScriptBox.Text = RegisterScript;
        OffRow.Visibility = watching ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"지금 켜기"를 눌렀다.</summary>
    public bool EnableRequested { get; private set; }

    private void Enable_Click(object sender, RoutedEventArgs e)
    {
        EnableRequested = true;
        Close();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(_folder);
            Process.Start(psi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Toast.Show("폴더를 열 수 없어요", false);
        }
    }

    private void CopyFolder_Click(object sender, RoutedEventArgs e) => Copy(_folder, "경로를 복사했어요");
    private void CopyScript_Click(object sender, RoutedEventArgs e) => Copy(RegisterScript, "명령을 복사했어요");

    private void Copy(string text, string done)
    {
        try { Clipboard.SetText(text); Toast.Show(done, true); }
        catch (ExternalException) { Toast.Show("복사하지 못했어요", false); }
    }
}
