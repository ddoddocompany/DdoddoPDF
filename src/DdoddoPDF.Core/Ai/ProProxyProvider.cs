using System.Text.Json;
using System.Text.Json.Nodes;

namespace DdoddoPDF.Core.Ai;

/// <summary>Pro 구독 서버(<c>server\</c>)를 부른다. 서버의 Gemini 키는 앱에 없다.</summary>
public sealed class ProProxyProvider : IAiProvider
{
    private readonly HttpClient _client;
    private readonly Uri? _baseUri;
    private readonly string _licenseKey;
    private readonly string _deviceId;
    private readonly TimeSpan _timeout;

    public ProProxyProvider(string? serverUrl, string? licenseKey, string deviceId, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _baseUri = ParseServerUrl(serverUrl);
        _licenseKey = (licenseKey ?? "").Trim();
        _deviceId = deviceId;
        _client = AiHttp.Create(handler);
        _timeout = timeout ?? AiHttp.DefaultTimeout;
    }

    /// <summary>https 주소만 받는다. http 는 이 PC 안(localhost)일 때만.</summary>
    public static Uri? ParseServerUrl(string? url)
        => Uri.TryCreate((url ?? "").Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            && uri.UserInfo.Length == 0
            ? uri : null;

    public async Task<LicenseStatus> ActivateAsync(string deviceName, CancellationToken cancellationToken = default)
    {
        RequireKey();
        using var request = CreateRequest(HttpMethod.Post, "api/v1/license/activate", authenticate: false);
        request.Content = AiHttp.Json(new JsonObject { ["license_key"] = _licenseKey, ["device_id"] = _deviceId, ["device_name"] = deviceName });
        using var document = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return ReadStatus(document.RootElement);
    }

    public async Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, "api/v1/license/status");
        using var document = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return ReadStatus(document.RootElement);
    }

    public async Task DeactivateAsync(CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Post, "api/v1/license/deactivate");
        using var document = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AiResponse> AnalyzeAsync(AiRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var message = CreateRequest(HttpMethod.Post, "api/v1/ai/summarize");
        message.Content = AiHttp.Json(new JsonObject
        {
            ["mode"] = request.ModeName,
            ["pages_text"] = request.PagesText,
            ["question"] = request.Question,
            ["language"] = request.Language,
        });
        using var document = await SendAsync(message, cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (!root.TryGetProperty("result", out var result)) throw Bad();
        return new AiResponse(AiResultParser.Parse(result), Number(root, "credits_used"), Number(root, "credits_limit"));
    }

    private void RequireKey()
    {
        if (!AiHttp.IsHeaderSafe(_licenseKey))
            throw new AiException(AiErrorKind.InvalidKey, "라이선스 키 모양이 올바르지 않아요. 다시 확인해 주세요.");
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, bool authenticate = true)
    {
        if (_baseUri == null)
            throw new AiException(AiErrorKind.NotConfigured, "Pro 구독은 아직 준비 중이에요. 서버 주소가 설정되지 않았어요.");
        var request = new HttpRequestMessage(method, new Uri(_baseUri, path));
        if (authenticate)
        {
            RequireKey();
            request.Headers.Add("X-License-Key", _licenseKey);
            request.Headers.Add("X-Device-Id", _deviceId);
        }
        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (status, body) = await AiHttp.SendAsync(_client, request, _timeout, cancellationToken).ConfigureAwait(false);
        JsonDocument? document = null;
        try { document = JsonDocument.Parse(body); }
        catch (JsonException) { }
        if (status == 200 && document?.RootElement.ValueKind == JsonValueKind.Object) return document;
        using (document) throw ErrorFor(status, document);
    }

    private static AiException Bad() => new(AiErrorKind.BadResponse, "서버 응답을 읽지 못했어요. 다시 시도해 주세요.");

    private static AiException ErrorFor(int status, JsonDocument? body)
    {
        var root = body?.RootElement;
        string code = root is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
            ? e.GetString()! : "";
        return code switch
        {
            "invalid_license" or "authentication_required" => new(AiErrorKind.InvalidKey, "라이선스 키를 확인할 수 없어요. 키를 다시 확인해 주세요."),
            "license_inactive" => new(AiErrorKind.LicenseInactive, "구독이 끝났거나 멈춘 라이선스예요. 결제 상태를 확인해 주세요."),
            "device_not_activated" => new(AiErrorKind.DeviceNotActivated, "이 PC 가 등록되어 있지 않아요. 라이선스를 다시 활성화해 주세요."),
            "device_limit_exceeded" => new(AiErrorKind.DeviceLimit,
                $"등록할 수 있는 PC 수({Number(root!.Value, "devices_limit") ?? 3}대)를 넘었어요. 쓰지 않는 PC 에서 '이 PC 해제'를 한 뒤 다시 해 주세요."),
            "credits_exhausted" => new(AiErrorKind.CreditsExhausted, "이번 달 AI 사용 횟수를 모두 썼어요. 다음 달 1일에 다시 채워져요."),
            "rate_limit_exceeded" => new(AiErrorKind.RateLimited, "요청이 너무 잦아요. 1분쯤 뒤에 다시 해 주세요."),
            "document_too_large" or "request_too_large" => new(AiErrorKind.TooLarge, "보낸 글이 너무 길어요. 범위를 줄여 주세요."),
            "ai_upstream_failed" => new(AiErrorKind.Server, "AI 서버가 답하지 못했어요. 횟수는 차감되지 않았어요. 잠시 뒤에 다시 해 주세요."),
            _ => status switch
            {
                200 => Bad(),
                401 => new(AiErrorKind.InvalidKey, "라이선스 키를 확인할 수 없어요. 키를 다시 확인해 주세요."),
                403 => new(AiErrorKind.LicenseInactive, "이 라이선스로는 쓸 수 없어요."),
                429 => new(AiErrorKind.RateLimited, "요청이 너무 잦아요. 잠시 뒤에 다시 해 주세요."),
                _ => new(AiErrorKind.Server, $"Pro 서버 요청이 실패했어요. (오류 {status})"),
            },
        };
    }

    private static LicenseStatus ReadStatus(JsonElement root)
    {
        if (Number(root, "credits_limit") is not { } limit) throw Bad();
        return new LicenseStatus(Text(root, "plan"), Text(root, "status"), Number(root, "credits_used") ?? 0, limit,
            Text(root, "reset_at"), Number(root, "devices_active") ?? 0, Number(root, "devices_limit") ?? 0);
    }

    private static string Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static int? Number(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : null;
}
