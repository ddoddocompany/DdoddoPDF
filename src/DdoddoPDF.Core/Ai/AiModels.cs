using System.Globalization;
using System.Text.Json;

namespace DdoddoPDF.Core.Ai;

/// <summary>AI 요약의 세 가지 방식.</summary>
public enum AiMode { Summary, Contract, Qa }

/// <summary>계약서 점검의 주의 정도.</summary>
public enum RiskLevel { High, Medium, Info }

/// <summary>문서에서 따온 곳. Page 는 1부터이며 알 수 없으면 0.</summary>
public sealed record AiCitation(int Page, string Quote);

public sealed record AiBullet(string Text, int Page, string Quote);

public sealed record AiRiskItem(RiskLevel Level, string Title, string Detail, int Page, string Quote);

public sealed record AiSummaryResult(
    string Title,
    IReadOnlyList<string> Tldr,
    IReadOnlyList<AiBullet> Bullets,
    IReadOnlyList<AiRiskItem> Risks,
    string Answer,
    IReadOnlyList<AiCitation> Citations);

/// <summary>응답 하나. 크레딧은 Pro 일 때만 있다.</summary>
public sealed record AiResponse(AiSummaryResult Result, int? CreditsUsed = null, int? CreditsLimit = null);

/// <summary>보낼 내용. PagesText 는 <see cref="PdfTextExtractor"/> 가 만든 <c>[PAGE N]</c> 형식.</summary>
public sealed record AiRequest(AiMode Mode, string PagesText, string Question = "", string Language = "ko")
{
    public const int MaxQuestionLength = 2000;

    /// <summary>서버 규약의 mode 값.</summary>
    public string ModeName => Mode switch { AiMode.Contract => "contract", AiMode.Qa => "qa", _ => "summary" };
}

/// <summary>Pro 라이선스 상태.</summary>
public sealed record LicenseStatus(string Plan, string Status, int CreditsUsed, int CreditsLimit,
    string ResetAt, int DevicesActive, int DevicesLimit)
{
    public int CreditsRemaining => Math.Max(0, CreditsLimit - CreditsUsed);

    public string PlanName => Plan switch { "pro_annual" => "Pro 연간", "pro_monthly" => "Pro 월간", _ => "Pro" };
}

public enum AiErrorKind
{
    NotConfigured, InvalidKey, CreditsExhausted, RateLimited, DeviceLimit, LicenseInactive, DeviceNotActivated,
    TooLarge, Offline, Timeout, Server, BadResponse
}

/// <summary>
/// 사용자에게 그대로 보여 줄 수 있는 오류. 키나 서버 응답 원문을 담지 않도록 메시지는 늘 정해진 문장이고,
/// 안쪽 예외도 붙이지 않는다.
/// </summary>
public sealed class AiException(AiErrorKind kind, string message) : Exception(message)
{
    public AiErrorKind Kind { get; } = kind;
}

/// <summary>모델이 돌려준 JSON 을 읽는다. 빠진 값은 비우고, 지나치게 긴 값은 자른다.</summary>
public static class AiResultParser
{
    private const int MaxItems = 60, MaxText = 4000, MaxQuote = 300;

    private static AiException Bad() => new(AiErrorKind.BadResponse, "AI 응답을 읽지 못했어요. 다시 시도해 주세요.");

    public static AiSummaryResult Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            return Parse(document.RootElement);
        }
        catch (JsonException) { throw Bad(); }
    }

    public static AiSummaryResult Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Bad();
        var result = new AiSummaryResult(
            Text(root, "title", 300),
            Items(root, "tldr").Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => Clip(e.GetString(), MaxText)).Where(s => s.Length > 0).ToArray(),
            Objects(root, "bullets").Select(e => new AiBullet(Text(e, "text", MaxText), Page(e), Text(e, "quote", MaxQuote)))
                .Where(b => b.Text.Length > 0).ToArray(),
            Objects(root, "risks").Select(e => new AiRiskItem(Level(e), Text(e, "title", 300), Text(e, "detail", MaxText), Page(e), Text(e, "quote", MaxQuote)))
                .Where(r => r.Title.Length > 0 || r.Detail.Length > 0).ToArray(),
            Text(root, "answer", 20_000),
            Objects(root, "citations").Select(e => new AiCitation(Page(e), Text(e, "quote", MaxQuote)))
                .Where(c => c.Page > 0).Distinct().ToArray());
        if (result.Title.Length == 0 && result.Answer.Length == 0 && result.Tldr.Count == 0
            && result.Bullets.Count == 0 && result.Risks.Count == 0) throw Bad();
        return result;
    }

    private static IEnumerable<JsonElement> Items(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Take(MaxItems) : [];

    private static IEnumerable<JsonElement> Objects(JsonElement root, string name)
        => Items(root, name).Where(e => e.ValueKind == JsonValueKind.Object);

    private static string Clip(string? text, int max)
    {
        string s = (text ?? "").Trim();
        return s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];
    }

    private static string Text(JsonElement e, string name, int max)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Clip(v.GetString(), max) : "";

    private static int Page(JsonElement e)
    {
        if (!e.TryGetProperty("page", out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return Math.Max(0, n);
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s)) return Math.Max(0, s);
        return 0;
    }

    private static RiskLevel Level(JsonElement e) => Text(e, "level", 20).ToLowerInvariant() switch
    {
        "high" => RiskLevel.High,
        "medium" => RiskLevel.Medium,
        _ => RiskLevel.Info,
    };
}
