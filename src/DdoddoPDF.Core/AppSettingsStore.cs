using System.Text.Json;

namespace DdoddoPDF.Core;

public enum DefaultZoomMode
{
    FitWidth,
    FitPage,
    ActualSize
}

public enum DefaultViewMode
{
    Continuous,
    SinglePage,
    /// <summary>두 쪽 나란히(연속 스크롤).</summary>
    TwoPage
}

/// <summary>Application preferences persisted for the current user.</summary>
public sealed record AppSettings
{
    public bool ReopenLastDocuments { get; init; } = false;
    public bool RememberLastPage { get; init; } = true;
    public DefaultZoomMode DefaultZoom { get; init; } = DefaultZoomMode.FitWidth;
    public DefaultViewMode DefaultView { get; init; } = DefaultViewMode.Continuous;
    /// <summary>두 쪽 보기에서 첫 쪽(표지)을 따로 둔다.</summary>
    public bool TwoPageShowCover { get; init; } = true;
    public IReadOnlyList<string> LastOpenFiles { get; init; } = Array.Empty<string>();
    public double SidePanelWidth { get; init; } = 160.0;
    public AppThemeMode Theme { get; init; } = AppThemeMode.System;
    /// <summary>PDF 인쇄 받기 폴더를 지켜보다가 새 PDF 를 연다.</summary>
    public bool PrintWatchEnabled { get; init; } = false;
    /// <summary>빈 문자열이면 내 문서의 DdoddoPDF_Print.</summary>
    public string PrintWatchFolder { get; init; } = "";
    /// <summary>AI 요약에 쓰는 곳: "none", "byok"(내 Gemini 키), "pro"(구독). 키 자체는 여기 두지 않는다.</summary>
    public string AiModeProvider { get; init; } = "none";
    public string AiModelId { get; init; } = Ai.ByokGeminiProvider.DefaultModel;
    /// <summary>빈 문자열이면 프로그램에 든 기본값(<see cref="Ai.AiDefaults"/>)을 쓴다.</summary>
    public string ProServerUrl { get; init; } = "";
    public string PaddleCheckoutMonthlyUrl { get; init; } = "";
    public string PaddleCheckoutAnnualUrl { get; init; } = "";
}

/// <summary>Loads and atomically saves application preferences.</summary>
public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storeFilePath;

    public AppSettingsStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoPDF", "settings.json"))
    {
    }

    public AppSettingsStore(string storeFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeFilePath);
        _storeFilePath = Path.GetFullPath(storeFilePath);
    }

    public AppSettings Load()
    {
        if (!File.Exists(_storeFilePath))
            return new AppSettings();

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_storeFilePath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new AppSettings();

            var defaults = new AppSettings();
            return new AppSettings
            {
                ReopenLastDocuments = ReadBoolean(root, nameof(AppSettings.ReopenLastDocuments), defaults.ReopenLastDocuments),
                RememberLastPage = ReadBoolean(root, nameof(AppSettings.RememberLastPage), defaults.RememberLastPage),
                DefaultZoom = ReadEnum(root, nameof(AppSettings.DefaultZoom), defaults.DefaultZoom),
                DefaultView = ReadEnum(root, nameof(AppSettings.DefaultView), defaults.DefaultView),
                TwoPageShowCover = ReadBoolean(root, nameof(AppSettings.TwoPageShowCover), defaults.TwoPageShowCover),
                LastOpenFiles = ReadFiles(root),
                SidePanelWidth = NormalizeWidth(ReadDouble(root, nameof(AppSettings.SidePanelWidth), defaults.SidePanelWidth)),
                Theme = ReadEnum(root, nameof(AppSettings.Theme), defaults.Theme),
                PrintWatchEnabled = ReadBoolean(root, nameof(AppSettings.PrintWatchEnabled), defaults.PrintWatchEnabled),
                PrintWatchFolder = ReadString(root, nameof(AppSettings.PrintWatchFolder), defaults.PrintWatchFolder),
                AiModeProvider = NormalizeAiMode(ReadString(root, nameof(AppSettings.AiModeProvider), defaults.AiModeProvider)),
                AiModelId = Ai.ByokGeminiProvider.NormalizeModel(ReadString(root, nameof(AppSettings.AiModelId), defaults.AiModelId)),
                ProServerUrl = ReadString(root, nameof(AppSettings.ProServerUrl), defaults.ProServerUrl),
                PaddleCheckoutMonthlyUrl = ReadString(root, nameof(AppSettings.PaddleCheckoutMonthlyUrl), defaults.PaddleCheckoutMonthlyUrl),
                PaddleCheckoutAnnualUrl = ReadString(root, nameof(AppSettings.PaddleCheckoutAnnualUrl), defaults.PaddleCheckoutAnnualUrl)
            };
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
        catch (NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings with
        {
            SidePanelWidth = NormalizeWidth(settings.SidePanelWidth),
            LastOpenFiles = NormalizeFiles(settings.LastOpenFiles)
        };

        var directory = Path.GetDirectoryName(_storeFilePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = _storeFilePath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(normalized, JsonOptions));
            File.Move(tempPath, _storeFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public void Reset() => Save(new AppSettings());

    private static bool ReadBoolean(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var value) && (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;

    private static string ReadString(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : fallback;

    private static double ReadDouble(JsonElement root, string name, double fallback) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var result) && double.IsFinite(result)
            ? result
            : fallback;

    private static T ReadEnum<T>(JsonElement root, string name, T fallback) where T : struct, Enum
    {
        if (!root.TryGetProperty(name, out var value))
            return fallback;
        if (value.ValueKind == JsonValueKind.String && Enum.TryParse<T>(value.GetString(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && Enum.IsDefined(typeof(T), number))
            return (T)Enum.ToObject(typeof(T), number);
        return fallback;
    }

    private static IReadOnlyList<string> ReadFiles(JsonElement root)
    {
        if (!root.TryGetProperty(nameof(AppSettings.LastOpenFiles), out var value) || value.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        return NormalizeFiles(value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()!));
    }

    private static IReadOnlyList<string> NormalizeFiles(IEnumerable<string>? files) =>
        (files ?? []).Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string NormalizeAiMode(string mode) => mode is "byok" or "pro" ? mode : "none";

    private static double NormalizeWidth(double width) => Math.Clamp(double.IsFinite(width) ? width : 160.0, 100.0, 480.0);
}
