using System.Diagnostics;
using System.IO;
using System.Net.Http;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;

namespace DdoddoPDF.App.Services;

/// <summary>AI 기능이 쓰는 것들(키 저장소, 설정, HTTP). 시험에서는 임시 저장소와 가짜 HTTP 를 넣는다.</summary>
internal sealed class AiServices
{
    private readonly Func<AppSettings> _settings;
    private readonly Func<AppSettings, bool> _save;
    private readonly HttpMessageHandler? _handler;

    public AiServices(SecureKeyStore keys, Func<AppSettings> settings, Func<AppSettings, bool> save, HttpMessageHandler? handler = null)
    {
        Keys = keys;
        _settings = settings;
        _save = save;
        _handler = handler;
    }

    public static AiServices CreateDefault()
    {
        // 화면 촬영 모드는 이 PC 에 저장한 키를 읽지 않는다.
        var keys = App.IsCapturing
            ? new SecureKeyStore(Path.Combine(Path.GetTempPath(), "ddoddopdf-capture-" + Environment.ProcessId, "secrets.dat"))
            : new SecureKeyStore();
        return new AiServices(keys, () => App.Settings, App.TrySaveSettings);
    }

    public SecureKeyStore Keys { get; }
    public AppSettings Settings => _settings();
    public bool Save(AppSettings settings) => _save(settings);

    /// <summary>마지막으로 확인한 Pro 상태(잔여 횟수 표시용).</summary>
    public LicenseStatus? LastStatus { get; set; }

    /// <summary>"byok", "pro", "none". 설정에 골라 둔 방식의 키가 실제로 있을 때만 그 방식이다.</summary>
    public string ActiveMode => Settings.AiModeProvider switch
    {
        "byok" when Keys.HasGeminiKey => "byok",
        "pro" when Keys.HasLicenseKey => "pro",
        _ => "none",
    };

    public void SetMode(string mode) => Save(Settings with { AiModeProvider = mode });

    public ByokGeminiProvider CreateByok(string? key = null)
        => new(key ?? Keys.GetGeminiKey() ?? "", Settings.AiModelId, _handler);

    public ProProxyProvider CreatePro(string? licenseKey = null)
        => new(AiDefaults.Effective(Settings.ProServerUrl, AiDefaults.ProServerUrl),
            licenseKey ?? Keys.GetLicenseKey(), Keys.GetOrCreateDeviceId(), _handler);

    public bool ProAvailable
        => ProProxyProvider.ParseServerUrl(AiDefaults.Effective(Settings.ProServerUrl, AiDefaults.ProServerUrl)) != null;

    public string? MonthlyCheckoutUrl => AiDefaults.CheckoutUrl(Settings.PaddleCheckoutMonthlyUrl, AiDefaults.PaddleCheckoutMonthlyUrl);
    public string? AnnualCheckoutUrl => AiDefaults.CheckoutUrl(Settings.PaddleCheckoutAnnualUrl, AiDefaults.PaddleCheckoutAnnualUrl);

    /// <summary>https 주소를 기본 브라우저로 연다. 열지 못하면 false.</summary>
    public static bool OpenWebPage(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>예외를 화면에 보일 문장으로. 키 저장 실패 같은 파일 오류도 여기서 바꾼다.</summary>
    public static string? Describe(Exception ex) => ex switch
    {
        AiException => ex.Message,
        IOException or UnauthorizedAccessException => "저장 파일을 읽거나 쓰지 못했어요. 잠시 뒤에 다시 해 주세요.",
        System.Security.Cryptography.CryptographicException => "키를 암호화해 저장하지 못했어요.",
        _ => null,
    };
}
