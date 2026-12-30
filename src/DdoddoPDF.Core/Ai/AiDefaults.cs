namespace DdoddoPDF.Core.Ai;

/// <summary>
/// 배포할 때 채우는 Pro 구독 주소. 서버를 배포하고 Paddle 상품을 만들기 전에는 비워 둔다
/// (비어 있으면 화면에 "준비 중"으로 보인다). settings.json 값이 있으면 그것이 먼저다.
/// </summary>
public static class AiDefaults
{
    public const string ProServerUrl = "";
    public const string PaddleCheckoutMonthlyUrl = "";
    public const string PaddleCheckoutAnnualUrl = "";
    public const string GeminiKeyPageUrl = "https://aistudio.google.com/apikey";

    public static string Effective(string? setting, string builtIn) => string.IsNullOrWhiteSpace(setting) ? builtIn : setting.Trim();

    /// <summary>결제 페이지로 열 수 있는 주소(https)만 돌려준다.</summary>
    public static string? CheckoutUrl(string? setting, string builtIn)
        => Uri.TryCreate(Effective(setting, builtIn), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri : null;
}
