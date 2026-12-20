namespace DdoddoPDF.Core;

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

/// <summary>Color values used by the application UI, represented as hex strings.</summary>
public sealed record UiThemePalette(
    string Accent,
    string AccentHover,
    string AccentSoft,
    string Background,
    string Surface,
    string Panel,
    string Ink,
    string Muted,
    string Line,
    string ToastBg,
    string ToastErrorBg,
    string ToastFg)
{
    public static UiThemePalette Light { get; } = new(
        "#C62828", "#9E1F1F", "#FDECEC", "#FFFFFF", "#FFFFFF", "#F6F8FA",
        "#1F2328", "#6E7781", "#D8DEE4", "#EB1F2328", "#EB9A1B24", "#FFFFFF");

    public static UiThemePalette Dark { get; } = new(
        "#EF5350", "#E53935", "#3A1E20", "#16181D", "#1E2128", "#232730",
        "#F0F2F5", "#9AA3B2", "#323744", "#EB1F2328", "#EB9A1B24", "#FFFFFF");

    public static UiThemePalette Resolve(AppThemeMode mode, bool systemIsDark) => mode switch
    {
        AppThemeMode.System => systemIsDark ? Dark : Light,
        AppThemeMode.Light => Light,
        AppThemeMode.Dark => Dark,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown theme mode.")
    };
}
