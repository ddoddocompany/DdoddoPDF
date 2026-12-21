namespace DdoddoPDF.Core;

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

/// <summary>Color values used by the application UI, represented as hex strings.</summary>
/// <param name="OnAccent">Text on an accent-colored button.</param>
/// <param name="Desk">Area around the PDF pages.</param>
/// <param name="MatchBg">Search highlight behind <see cref="Ink"/> text (Markdown).</param>
/// <param name="CurrentMatchBg">Highlight of the selected search result.</param>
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
    string ToastFg,
    string OnAccent,
    string Desk,
    string MatchBg,
    string CurrentMatchBg)
{
    public static UiThemePalette Light { get; } = new(
        "#C62828", "#9E1F1F", "#FDECEC", "#FFFFFF", "#FFFFFF", "#F6F8FA",
        "#1F2328", "#59636E", "#D0D7DE", "#EB1F2328", "#EB9A1B24", "#FFFFFF",
        "#FFFFFF", "#E6E6E6", "#FFE866", "#FFB057");

    public static UiThemePalette Dark { get; } = new(
        "#F4706D", "#F78E8B", "#4A2427", "#16181D", "#1E2128", "#232730",
        "#F0F2F5", "#A9B2C1", "#3A4050", "#EB1F2328", "#EB9A1B24", "#FFFFFF",
        "#16181D", "#101216", "#6B5800", "#94480A");

    public static UiThemePalette Resolve(AppThemeMode mode, bool systemIsDark) => mode switch
    {
        AppThemeMode.System => systemIsDark ? Dark : Light,
        AppThemeMode.Light => Light,
        AppThemeMode.Dark => Dark,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown theme mode.")
    };
}
