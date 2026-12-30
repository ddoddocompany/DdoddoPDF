using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DdoddoPDF.Core.Ai;

/// <summary>문서 분석을 해 주는 곳(내 Gemini 키 또는 Pro 서버).</summary>
public interface IAiProvider
{
    /// <summary>실패하면 <see cref="AiException"/>, 사용자가 취소하면 <see cref="OperationCanceledException"/>.</summary>
    Task<AiResponse> AnalyzeAsync(AiRequest request, CancellationToken cancellationToken = default);
}

/// <summary>두 프로바이더가 함께 쓰는 HTTP 처리.</summary>
internal static class AiHttp
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    // 넘겨주기(redirect)를 따라가지 않는다. 따라가면 키를 담은 헤더가 다른 곳으로 갈 수 있다.
    private static readonly Lazy<HttpMessageHandler> Shared = new(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    });

    public static HttpClient Create(HttpMessageHandler? handler) => new(handler ?? Shared.Value, disposeHandler: false)
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,   // 아래 SendAsync 에서 건다
        MaxResponseContentBufferSize = 8 * 1024 * 1024,
    };

    // 한글을 \uXXXX(6바이트)로 바꾸지 않고 UTF-8(3바이트)로 보낸다. 바꾸면 긴 문서가 서버의 본문 크기 상한을 넘는다.
    private static readonly JsonSerializerOptions Utf8Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static StringContent Json(JsonObject body) => new(body.ToJsonString(Utf8Options), Encoding.UTF8, "application/json");

    public static async Task<(int Status, string Body)> SendAsync(HttpClient client, HttpRequestMessage request,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await client.SendAsync(request, limit.Token).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            return ((int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiException(AiErrorKind.Timeout, "응답이 너무 오래 걸려 멈췄어요. 범위를 줄이거나 잠시 뒤에 다시 해 주세요.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new AiException(AiErrorKind.Offline, "서버에 연결하지 못했어요. 인터넷 연결을 확인해 주세요.");
        }
    }

    /// <summary>헤더에 실을 수 있는 키인가(빈칸·줄바꿈·한글이 없어야 한다).</summary>
    public static bool IsHeaderSafe(string? value)
        => !string.IsNullOrEmpty(value) && value.Length <= 512 && value.All(c => c is > ' ' and <= '~');
}
