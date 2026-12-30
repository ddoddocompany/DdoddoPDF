using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;

namespace DdoddoPDF.Tests;

/// <summary>v1.0.0: 글 뽑기·원가 방어, 암호화 키 저장, Gemini(BYOK)·Pro 서버 호출. HTTP 는 모두 가짜다.</summary>
public sealed class Release100AiBmTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-v100-" + Guid.NewGuid().ToString("N"));
    private const string Key = "AIzaTestKey-0123456789abcdefghij";
    private const string License = "DPDF-1111-2222-3333-4444";

    public Release100AiBmTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Task<PdfDocument> Open(byte[] data) => PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(data));

    private static readonly string[] ThreePages =
    [
        "The first page explains the service terms.",
        "Automatic renewal happens every year unless cancelled.",
        "The third page lists the contact information here.",
    ];

    // ---------- 글 뽑기 ----------

    [Fact]
    public async Task Extractor_MarksPages_AndTakesOnlyTheAskedRange()
    {
        using var doc = await Open(SamplePdf.CreateText(ThreePages));

        var all = await PdfTextExtractor.ExtractAsync(doc, 1, 3);
        var middle = await PdfTextExtractor.ExtractAsync(doc, 2, 2);
        var swapped = await PdfTextExtractor.ExtractAsync(doc, 99, 2);

        Assert.StartsWith("[PAGE 1]\nThe first page", all.Text);
        Assert.Contains("\n[PAGE 2]\nAutomatic renewal", all.Text);
        Assert.Contains("\n[PAGE 3]\nThe third page", all.Text);
        Assert.True(all.HasText);
        Assert.Equal("1-3쪽", all.RangeLabel);
        Assert.True(all.EstimatedTokens > 0);
        Assert.StartsWith("[PAGE 2]\n", middle.Text);
        Assert.DoesNotContain("[PAGE 1]", middle.Text);
        Assert.Equal("2쪽", middle.RangeLabel);
        Assert.Equal((2, 3), (swapped.StartPage, swapped.EndPage));
    }

    [Fact]
    public void Extractor_NormalizesSpacesAndControlCharacters()
    {
        Assert.Equal("가 나\n다 라", PdfTextExtractor.Normalize("  가 \t  나 \r\n\r\n  다\u0002\uFFFE\u00A0라  \n"));
        Assert.Equal("", PdfTextExtractor.Normalize(" \r\n \t"));
        Assert.Equal(2, PdfTextExtractor.EstimateTokens("abcdefgh"));
        Assert.Equal(2, PdfTextExtractor.EstimateTokens("가나다"));
    }

    [Fact]
    public async Task Extractor_DetectsScannedDocuments()
    {
        using var blank = await Open(SamplePdf.CreateText("", ""));
        using var tiny = await Open(SamplePdf.CreateText("page 1", "2"));

        var none = await PdfTextExtractor.ExtractAsync(blank, 1, 2);
        var few = await PdfTextExtractor.ExtractAsync(tiny, 1, 2);

        Assert.False(none.HasText);
        Assert.Equal(0, none.CharCount);
        Assert.False(few.HasText);   // 쪽 표시는 글자 수에 넣지 않는다
        Assert.False(few.ExceedsLimit);
    }

    [Fact]
    public async Task Extractor_GuardsPageAndCharacterLimits()
    {
        using var huge = await Open(SamplePdf.Create(Enumerable.Repeat((200, 300), PdfTextExtractor.MaxPages + 5).ToArray()));
        var tooManyPages = await PdfTextExtractor.ExtractAsync(huge, 1, huge.PageCount);
        Assert.True(tooManyPages.ExceedsLimit);
        Assert.Empty(tooManyPages.Text);
        Assert.False((await PdfTextExtractor.ExtractAsync(huge, 1, PdfTextExtractor.MaxPages)).ExceedsLimit);

        var nearby = await PdfTextExtractor.ExtractNearbyAsync(huge, 100);
        Assert.Equal((90, 110), (nearby.StartPage, nearby.EndPage));
        var atStart = await PdfTextExtractor.ExtractNearbyAsync(huge, 1);
        Assert.Equal((1, 11), (atStart.StartPage, atStart.EndPage));

        using var doc = await Open(SamplePdf.CreateText(ThreePages));
        Assert.True((await PdfTextExtractor.ExtractAsync(doc, 1, 3, maxChars: 80)).ExceedsLimit);
        var squeezed = await PdfTextExtractor.ExtractNearbyAsync(doc, 2, maxChars: 80);
        Assert.False(squeezed.ExceedsLimit);
        Assert.Equal((2, 2), (squeezed.StartPage, squeezed.EndPage));
        Assert.True(squeezed.Text.Length <= 80);
        Assert.True((await PdfTextExtractor.ExtractNearbyAsync(doc, 2, maxChars: 10)).ExceedsLimit);
    }

    [Fact]
    public async Task Extractor_CanBeCancelled()
    {
        using var doc = await Open(SamplePdf.CreateText(ThreePages));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PdfTextExtractor.ExtractAsync(doc, 1, 3, cancel.Token));
    }

    // ---------- 인용 찾기 ----------

    [Theory]
    [InlineData("Automatic renewal happens", true)]
    [InlineData("automatic   RENEWAL\nhappens", true)]        // 대소문자·줄바꿈 무시
    [InlineData("Automatic renewal happens every month", false)] // 끝이 다르면 긴 같은 부분
    public async Task QuoteLocator_FindsTheQuoteByCharacterIndex(string quote, bool exact)
    {
        using var doc = await Open(SamplePdf.CreateText(ThreePages));
        var codes = await doc.GetPageCodePointsAsync(1);

        var match = QuoteLocator.Find(codes, quote);

        Assert.NotNull(match);
        Assert.Equal(exact, match.Value.Exact);
        Assert.Equal(0, match.Value.Start);
        Assert.StartsWith("Automatic renewal", await doc.GetTextAsync(1, match.Value.Start, match.Value.Count));
        Assert.NotEmpty(await doc.GetTextRectsAsync(1, match.Value.Start, match.Value.Count));
    }

    [Fact]
    public void QuoteLocator_RejectsUnrelatedOrTooShortFragments()
    {
        int[] page = "계약은 해마다 “자동으로” 갱신됩니다. ﬁnal".Select(c => (int)c).ToArray();

        Assert.True(QuoteLocator.Find(page, "\"자동으로\" 갱신")!.Value.Exact);
        Assert.True(QuoteLocator.Find(page, "final")!.Value.Exact);
        Assert.Null(QuoteLocator.Find(page, "위약금은 총액의 삼십 퍼센트입니다"));
        Assert.Null(QuoteLocator.Find(page, "갱신 안 함"));
        Assert.Null(QuoteLocator.Find(page, "   "));
        Assert.Null(QuoteLocator.Find([], "자동"));
        Assert.Null(QuoteLocator.Find([0, 0xD800, 0x110000], "자동"));   // 이상한 글자 값에도 멈추지 않는다
    }

    // ---------- 키 저장 ----------

    [Fact]
    public void SecureKeyStore_EncryptsRestoresAndDeletes()
    {
        string file = Path.Combine(_dir, "secrets.dat");
        var store = new SecureKeyStore(file);
        Assert.False(store.HasGeminiKey);
        Assert.False(File.Exists(file));

        store.SetGeminiKey("  " + Key + "  ");
        store.SetLicenseKey(License);
        string device = store.GetOrCreateDeviceId();

        var again = new SecureKeyStore(file);
        Assert.Equal(Key, again.GetGeminiKey());
        Assert.Equal(License, again.GetLicenseKey());
        Assert.Equal(device, again.GetOrCreateDeviceId());
        Assert.Matches("^[0-9a-f]{32}$", device);
        Assert.DoesNotContain(Key, again.ToString());

        // 파일 어디에도 원문이 없다(UTF-8, UTF-16 모두).
        byte[] bytes = File.ReadAllBytes(file);
        foreach (string secret in new[] { Key, License, device, "GeminiKey" })
        {
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)));
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(secret)));
        }

        again.SetGeminiKey(null);
        Assert.False(again.HasGeminiKey);
        Assert.True(again.HasLicenseKey);
        Assert.Equal(device, again.GetOrCreateDeviceId());
        again.Clear();
        Assert.False(File.Exists(file));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void SecureKeyStore_TreatsAForeignOrBrokenFileAsEmpty()
    {
        string file = Path.Combine(_dir, "secrets.dat");
        File.WriteAllBytes(file, [1, 2, 3, 4, 5]);
        var store = new SecureKeyStore(file);

        Assert.Null(store.GetGeminiKey());
        store.SetGeminiKey(Key);
        Assert.Equal(Key, store.GetGeminiKey());
    }

    [Fact]
    public void SecureKeyStore_DoesNotOverwriteAFileItCannotRead()
    {
        string file = Path.Combine(_dir, "secrets.dat");
        var store = new SecureKeyStore(file);
        store.SetLicenseKey(License);

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => store.SetGeminiKey(Key));

        Assert.Equal(License, store.GetLicenseKey());
    }

    // ---------- 설정 ----------

    [Fact]
    public void Settings_KeepAiChoices_AndRejectOddValues()
    {
        var store = new AppSettingsStore(Path.Combine(_dir, "settings.json"));
        var defaults = store.Load();
        Assert.Equal("none", defaults.AiModeProvider);
        Assert.Equal("gemini-3.8-flash", defaults.AiModelId);
        Assert.Equal("", defaults.ProServerUrl);

        store.Save(defaults with { AiModeProvider = "pro", AiModelId = "gemini-x.1", ProServerUrl = "https://pro.example.test", PaddleCheckoutMonthlyUrl = "https://pay.example.test/m" });
        var loaded = store.Load();
        Assert.Equal(("pro", "gemini-x.1", "https://pro.example.test", "https://pay.example.test/m"),
            (loaded.AiModeProvider, loaded.AiModelId, loaded.ProServerUrl, loaded.PaddleCheckoutMonthlyUrl));

        File.WriteAllText(Path.Combine(_dir, "settings.json"), """{"AiModeProvider":"root","AiModelId":"../../x?key=1"}""");
        Assert.Equal("none", store.Load().AiModeProvider);
        Assert.Equal("gemini-3.8-flash", store.Load().AiModelId);
    }

    [Fact]
    public void Urls_OnlySecureAddressesAreUsed()
    {
        Assert.NotNull(ProProxyProvider.ParseServerUrl("https://pro.example.test/api"));
        Assert.NotNull(ProProxyProvider.ParseServerUrl("http://127.0.0.1:8790"));
        Assert.Null(ProProxyProvider.ParseServerUrl("http://pro.example.test"));
        Assert.Null(ProProxyProvider.ParseServerUrl("https://user:pw@pro.example.test"));
        Assert.Null(ProProxyProvider.ParseServerUrl(""));
        Assert.Null(AiDefaults.CheckoutUrl("file:///c:/x.exe", ""));
        Assert.Null(AiDefaults.CheckoutUrl("", AiDefaults.PaddleCheckoutAnnualUrl));
        Assert.Equal("https://pay.example.test/a", AiDefaults.CheckoutUrl("https://pay.example.test/a", ""));
    }

    // ---------- 결과 읽기 ----------

    [Fact]
    public void Parser_ReadsAllFields_AndToleratesGaps()
    {
        var result = AiResultParser.Parse(ResultJson);

        Assert.Equal("이용 약관 요약", result.Title);
        Assert.Equal(3, result.Tldr.Count);
        Assert.Equal((2, "Automatic renewal"), (result.Bullets[0].Page, result.Bullets[0].Quote));
        Assert.Equal(RiskLevel.High, result.Risks[0].Level);
        Assert.Equal("해마다 자동 갱신돼요.", result.Answer);
        Assert.Equal(new AiCitation(2, "Automatic renewal"), Assert.Single(result.Citations));

        var loose = AiResultParser.Parse("""{"title":"제목","bullets":[{"text":"글","page":"3"},{"page":1},7],"risks":[{"level":"??","detail":"d","page":-4}]}""");
        Assert.Equal(3, Assert.Single(loose.Bullets).Page);
        Assert.Equal((RiskLevel.Info, 0), (loose.Risks[0].Level, loose.Risks[0].Page));
        Assert.Empty(loose.Tldr);
    }

    [Theory]
    [InlineData("그냥 글")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"title":5,"tldr":"x"}""")]
    public void Parser_RejectsUnreadableResults(string json)
        => Assert.Equal(AiErrorKind.BadResponse, Assert.Throws<AiException>(() => AiResultParser.Parse(json)).Kind);

    // ---------- BYOK ----------

    private const string ResultJson = """
        {"title":"이용 약관 요약","tldr":["하나","둘","셋"],
         "bullets":[{"text":"자동 갱신","page":2,"quote":"Automatic renewal"}],
         "risks":[{"level":"high","title":"자동 갱신","detail":"해지하지 않으면 갱신","page":2,"quote":"unless cancelled"}],
         "answer":"해마다 자동 갱신돼요.","citations":[{"page":2,"quote":"Automatic renewal"}]}
        """;

    private static string GeminiReply(string text, string finish = "STOP") => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { parts = new[] { new { text } } }, finishReason = finish } },
    });

    [Fact]
    public async Task Byok_SendsTheKeyInTheHeaderOnly_AndParsesTheSchemaResult()
    {
        var fake = new FakeHandler(_ => (200, GeminiReply(ResultJson)));
        var provider = new ByokGeminiProvider(Key, null, fake);

        var response = await provider.AnalyzeAsync(new AiRequest(AiMode.Qa, "[PAGE 1]\n본문", "갱신은?"));

        var sent = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent", sent.Url);
        Assert.Equal(Key, sent.Header("x-goog-api-key"));
        Assert.DoesNotContain(Key, sent.Url);
        Assert.DoesNotContain(Key, sent.Body);
        using var body = JsonDocument.Parse(sent.Body);
        var config = body.RootElement.GetProperty("generationConfig");
        Assert.Equal("application/json", config.GetProperty("responseMimeType").GetString());
        var properties = config.GetProperty("responseSchema").GetProperty("properties");
        foreach (string name in new[] { "title", "tldr", "bullets", "risks", "answer", "citations" })
            Assert.True(properties.TryGetProperty(name, out _), name);
        var parts = body.RootElement.GetProperty("contents")[0].GetProperty("parts");
        Assert.Contains("[PAGE 1]", parts[0].GetProperty("text").GetString());
        Assert.Contains("갱신은?", parts[1].GetProperty("text").GetString());
        Assert.Equal("해마다 자동 갱신돼요.", response.Result.Answer);
        Assert.Null(response.CreditsUsed);
    }

    [Fact]
    public async Task Byok_UsesTheChosenModel_AndTestsWithoutGenerating()
    {
        var fake = new FakeHandler(_ => (200, "{}"));
        await new ByokGeminiProvider(Key, "gemini-9.9-pro", fake).TestAsync();

        var sent = Assert.Single(fake.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-9.9-pro", sent.Url);
        Assert.Equal(Key, sent.Header("x-goog-api-key"));
    }

    [Theory]
    [InlineData(400, """{"error":{"message":"API key not valid.","status":"INVALID_ARGUMENT"}}""", AiErrorKind.InvalidKey)]
    [InlineData(401, "{}", AiErrorKind.InvalidKey)]
    [InlineData(403, "{}", AiErrorKind.InvalidKey)]
    [InlineData(404, "{}", AiErrorKind.NotConfigured)]
    [InlineData(429, "{}", AiErrorKind.RateLimited)]
    [InlineData(503, "<html>", AiErrorKind.Server)]
    [InlineData(400, "{}", AiErrorKind.Server)]
    public async Task Byok_MapsErrorsWithoutLeakingTheKey(int status, string reply, AiErrorKind kind)
    {
        var fake = new FakeHandler(_ => (status, reply + Key));   // 서버가 키를 되돌려 줘도
        var error = await Assert.ThrowsAsync<AiException>(() => new ByokGeminiProvider(Key, null, fake).AnalyzeAsync(new AiRequest(AiMode.Summary, "x")));

        Assert.Equal(kind, error.Kind);
        Assert.DoesNotContain(Key, error.ToString());
        Assert.Matches("[가-힣]", error.Message);
    }

    [Theory]
    [InlineData("""{"promptFeedback":{"blockReason":"SAFETY"}}""", AiErrorKind.BadResponse)]
    [InlineData("""{"candidates":[{"finishReason":"SAFETY"}]}""", AiErrorKind.BadResponse)]
    [InlineData("""{"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"{"}]}}]}""", AiErrorKind.TooLarge)]
    [InlineData("""{"candidates":[{"content":{"parts":[{"text":"not json"}]}}]}""", AiErrorKind.BadResponse)]
    [InlineData("not json", AiErrorKind.BadResponse)]
    public async Task Byok_HandlesUnusableReplies(string reply, AiErrorKind kind)
    {
        var fake = new FakeHandler(_ => (200, reply));
        var error = await Assert.ThrowsAsync<AiException>(() => new ByokGeminiProvider(Key, null, fake).AnalyzeAsync(new AiRequest(AiMode.Summary, "x")));
        Assert.Equal(kind, error.Kind);
    }

    [Fact]
    public async Task Byok_RejectsKeysThatCannotBeAHeader()
    {
        var fake = new FakeHandler(_ => (200, "{}"));
        var error = await Assert.ThrowsAsync<AiException>(() => new ByokGeminiProvider("bad\r\nkey", null, fake).TestAsync());

        Assert.Equal(AiErrorKind.InvalidKey, error.Kind);
        Assert.Empty(fake.Requests);
        Assert.False(ByokGeminiProvider.LooksLikeKey("짧음"));
        Assert.False(ByokGeminiProvider.LooksLikeKey("AIza with a space 0123456789"));
        Assert.True(ByokGeminiProvider.LooksLikeKey(Key));
    }

    [Fact]
    public async Task Http_ReportsOfflineTimeoutAndUserCancel()
    {
        var offline = new FakeHandler(_ => throw new HttpRequestException("no network " + Key));
        var error = await Assert.ThrowsAsync<AiException>(() => new ByokGeminiProvider(Key, null, offline).TestAsync());
        Assert.Equal(AiErrorKind.Offline, error.Kind);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(Key, error.ToString());

        var slow = new FakeHandler(_ => (200, "{}")) { Delay = TimeSpan.FromSeconds(30) };
        error = await Assert.ThrowsAsync<AiException>(() => new ByokGeminiProvider(Key, null, slow, TimeSpan.FromMilliseconds(50)).TestAsync());
        Assert.Equal(AiErrorKind.Timeout, error.Kind);

        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ByokGeminiProvider(Key, null, slow).TestAsync(cancel.Token));
    }

    // ---------- Pro 서버 ----------

    private const string StatusJson = """
        {"ok":true,"plan":"pro_annual","status":"active","credits_used":12,"credits_limit":300,
         "reset_at":"2026-12-01T00:00:00Z","devices_active":2,"devices_limit":3}
        """;

    private static ProProxyProvider Pro(FakeHandler fake, string? key = License)
        => new("https://pro.example.test/", key, "device-1", fake);

    [Fact]
    public async Task Pro_ActivateStatusAndDeactivate_FollowTheServerContract()
    {
        var fake = new FakeHandler(r => (200, r.Url.EndsWith("deactivate", StringComparison.Ordinal) ? """{"ok":true,"deactivated":true}""" : StatusJson));

        var activated = await Pro(fake).ActivateAsync("내 PC");
        var status = await Pro(fake).GetStatusAsync();
        await Pro(fake).DeactivateAsync();

        var (a, s, d) = (fake.Requests[0], fake.Requests[1], fake.Requests[2]);
        Assert.Equal((HttpMethod.Post, "https://pro.example.test/api/v1/license/activate"), (a.Method, a.Url));
        using (var body = JsonDocument.Parse(a.Body))
        {
            Assert.Equal(License, body.RootElement.GetProperty("license_key").GetString());
            Assert.Equal("device-1", body.RootElement.GetProperty("device_id").GetString());
            Assert.Equal("내 PC", body.RootElement.GetProperty("device_name").GetString());
        }
        Assert.Equal((HttpMethod.Get, "https://pro.example.test/api/v1/license/status"), (s.Method, s.Url));
        Assert.Equal((HttpMethod.Post, "https://pro.example.test/api/v1/license/deactivate"), (d.Method, d.Url));
        foreach (var request in new[] { s, d })
        {
            Assert.Equal(License, request.Header("X-License-Key"));
            Assert.Equal("device-1", request.Header("X-Device-Id"));
        }
        Assert.Equal(288, activated.CreditsRemaining);
        Assert.Equal(("Pro 연간", 2, 3), (status.PlanName, status.DevicesActive, status.DevicesLimit));
    }

    [Fact]
    public async Task Pro_Summarize_SendsTheContractBody_AndReturnsCredits()
    {
        var fake = new FakeHandler(_ => (200, $$"""{"result":{{ResultJson}},"credits_used":13,"credits_limit":300}"""));

        var response = await Pro(fake).AnalyzeAsync(new AiRequest(AiMode.Contract, "[PAGE 1]\n본문"));

        var sent = Assert.Single(fake.Requests);
        Assert.Equal("https://pro.example.test/api/v1/ai/summarize", sent.Url);
        Assert.Equal(License, sent.Header("X-License-Key"));
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal(["language", "mode", "pages_text", "question"], body.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("contract", body.RootElement.GetProperty("mode").GetString());
        Assert.Equal("ko", body.RootElement.GetProperty("language").GetString());
        Assert.Equal((13, 300), (response.CreditsUsed, response.CreditsLimit));
        Assert.Single(response.Result.Risks);
    }

    [Fact]
    public async Task Pro_AFullSizeKoreanDocumentFitsTheServerBodyLimit()
    {
        var fake = new FakeHandler(_ => (200, $$"""{"result":{{ResultJson}},"credits_used":1,"credits_limit":300}"""));
        string text = "[PAGE 1]\n" + new string('가', PdfTextExtractor.MaxChars - 9);

        await Pro(fake).AnalyzeAsync(new AiRequest(AiMode.Summary, text));

        // server/app.py: 400_000 * 4 + 100_000 바이트를 넘으면 413
        string body = Assert.Single(fake.Requests).Body;
        Assert.True(Encoding.UTF8.GetByteCount(body) <= 1_700_000, Encoding.UTF8.GetByteCount(body).ToString());
        Assert.Contains("가가가", body);
    }

    [Theory]
    [InlineData(403, """{"error":"device_limit_exceeded","devices_limit":3}""", AiErrorKind.DeviceLimit)]
    [InlineData(403, """{"error":"invalid_license"}""", AiErrorKind.InvalidKey)]
    [InlineData(403, """{"error":"license_inactive"}""", AiErrorKind.LicenseInactive)]
    [InlineData(403, """{"error":"device_not_activated"}""", AiErrorKind.DeviceNotActivated)]
    [InlineData(401, """{"error":"authentication_required"}""", AiErrorKind.InvalidKey)]
    [InlineData(429, """{"error":"credits_exhausted","credits_used":300,"credits_limit":300}""", AiErrorKind.CreditsExhausted)]
    [InlineData(429, """{"error":"rate_limit_exceeded","retry_after_seconds":60}""", AiErrorKind.RateLimited)]
    [InlineData(413, """{"error":"document_too_large"}""", AiErrorKind.TooLarge)]
    [InlineData(502, """{"error":"ai_upstream_failed"}""", AiErrorKind.Server)]
    [InlineData(500, "<html>", AiErrorKind.Server)]
    [InlineData(200, "<html>", AiErrorKind.BadResponse)]
    [InlineData(200, "{}", AiErrorKind.BadResponse)]
    public async Task Pro_MapsServerErrors(int status, string reply, AiErrorKind kind)
    {
        var fake = new FakeHandler(_ => (status, reply));
        var error = await Assert.ThrowsAsync<AiException>(() => Pro(fake).AnalyzeAsync(new AiRequest(AiMode.Summary, "x")));

        Assert.Equal(kind, error.Kind);
        Assert.DoesNotContain(License, error.ToString());
        Assert.Matches("[가-힣]", error.Message);
    }

    [Fact]
    public async Task Pro_WithoutAServerOrAKey_SendsNothing()
    {
        var fake = new FakeHandler(_ => (200, StatusJson));

        var noServer = await Assert.ThrowsAsync<AiException>(() => new ProProxyProvider("", License, "d", fake).GetStatusAsync());
        var noKey = await Assert.ThrowsAsync<AiException>(() => Pro(fake, key: "").ActivateAsync("pc"));

        Assert.Equal(AiErrorKind.NotConfigured, noServer.Kind);
        Assert.Equal(AiErrorKind.InvalidKey, noKey.Kind);
        Assert.Empty(fake.Requests);
    }

    // ---------- 버전·라이선스 ----------

    [Fact]
    public void Release_IsVersion100_WithPdfSharpPinnedAndNoticesUpdated()
    {
        string root = RepositoryRoot();
        Assert.Contains("<Version>1.0.0</Version>", File.ReadAllText(Path.Combine(root, "Directory.Build.props")));
        Assert.Contains("<PackageReference Include=\"PDFsharp\" Version=\"[6.2.4]\" />",
            File.ReadAllText(Path.Combine(root, "src", "DdoddoPDF.Core", "DdoddoPDF.Core.csproj")));
        Assert.Contains("System.Security.Cryptography.ProtectedData", File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.txt")));
    }

    private static string RepositoryRoot([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}

/// <summary>보낸 것을 적어 두고 정해 둔 답을 돌려주는 HTTP.</summary>
internal sealed class FakeHandler(Func<FakeHandler.Sent, (int Status, string Body)> reply) : HttpMessageHandler
{
    internal sealed record Sent(HttpMethod Method, string Url, Dictionary<string, string> Headers, string Body)
    {
        public string? Header(string name) => Headers.GetValueOrDefault(name);
    }

    public List<Sent> Requests { get; } = [];
    public TimeSpan Delay { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var sent = new Sent(request.Method, request.RequestUri!.AbsoluteUri,
            request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase), body);
        Requests.Add(sent);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        var (status, text) = reply(sent);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}
