using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DdoddoPDF.Core;
using Microsoft.Win32;

namespace DdoddoPDF.App;

/// <summary>
/// 화면 테마(밝게·어둡게·윈도우 설정 따라가기)를 앱 리소스와 창 제목 표시줄에 반영한다.
/// 색 값은 <see cref="UiThemePalette"/> 에서 가져온다.
/// </summary>
internal static class ThemeManager
{
    private static AppThemeMode _mode = AppThemeMode.System;
    private static bool _isDark;
    private static readonly List<WeakReference<Window>> Windows = [];

    public static bool IsDark => _isDark;

    /// <summary>색이 바뀐 뒤 알린다. 색을 값으로 칠해 둔 화면이 다시 칠한다.</summary>
    public static event Action? Changed;

    public static void Initialize(AppThemeMode mode)
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && _mode == AppThemeMode.System)
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(_mode));
        };
        Apply(mode);
    }

    public static void Apply(AppThemeMode mode)
    {
        _mode = mode;
        var palette = UiThemePalette.Resolve(mode, SystemIsDark());
        _isDark = ReferenceEquals(palette, UiThemePalette.Dark);

        var res = Application.Current.Resources;
        void Set(string key, string hex) => res[key] = Brush(hex);
        Set("Accent", palette.Accent);
        Set("AccentHover", palette.AccentHover);
        Set("AccentSoft", palette.AccentSoft);
        Set("Ink", palette.Ink);
        Set("Muted", palette.Muted);
        Set("Line", palette.Line);
        Set("Panel", palette.Panel);
        Set("Surface", palette.Surface);
        Set("Card", palette.Surface);
        Set("Backdrop", palette.Background);
        Set("OnAccent", palette.OnAccent);
        Set("Desk", palette.Desk);
        Set("MatchBg", palette.MatchBg);
        Set("CurrentMatchBg", palette.CurrentMatchBg);
        // 기본 컨트롤(입력 칸, 목록, 콤보 상자)도 같은 색을 쓰게 한다.
        res[SystemColors.WindowBrushKey] = Brush(palette.Surface);
        res[SystemColors.WindowTextBrushKey] = Brush(palette.Ink);
        res[SystemColors.ControlBrushKey] = Brush(palette.Panel);
        res[SystemColors.ControlTextBrushKey] = Brush(palette.Ink);

        foreach (var wr in Windows.ToArray())
        {
            if (wr.TryGetTarget(out var w)) ApplyTitleBar(w);
            else Windows.Remove(wr);
        }
        Changed?.Invoke();
    }

    /// <summary>창을 등록한다. 지금 테마의 제목 표시줄 색을 적용하고, 테마가 바뀌면 다시 적용한다.</summary>
    public static void Attach(Window window)
    {
        Windows.Add(new WeakReference<Window>(window));
        window.SourceInitialized += (_, _) => ApplyTitleBar(window);
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) ApplyTitleBar(window);
    }

    private static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int on = _isDark ? 1 : 0;
        // 20: Windows 10 20H1 이후, 19: 그 전 빌드. 지원하지 않으면 조용히 무시된다.
        if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static bool SystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
