using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>
/// v1.0.0 화면: AI 패널의 요청 흐름, 인용 이동, 형광펜 저장, 플랜 창의 키·라이선스.
/// 키·설정·주석은 모두 임시 폴더에, HTTP 는 가짜. 창은 띄우지 않고 XAML 을 그대로 만든다.
/// </summary>
[Collection("PixelBufferPool")]
public sealed class Release100UiTests : IDisposable
{
    private const string Key = "AIzaTestKey-0123456789abcdefghij";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ddoddopdf-ui100-" + Guid.NewGuid().ToString("N"));

    public Release100UiTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private static readonly string[] Pages =
    [
        "The first page explains the service terms.",
        "Automatic renewal happens every year unless cancelled.",
        "The third page lists the contact information here.",
    ];

    private const string ResultJson = """
        {"title":"약관 요약","tldr":["하나","둘","셋"],
         "bullets":[{"text":"해마다 갱신","page":2,"quote":"Automatic renewal happens"},{"text":"없는 쪽","page":99,"quote":"x"}],
         "risks":[{"level":"high","title":"자동 갱신","detail":"해지해야 끝남","page":2,"quote":"unless cancelled"}],
         "answer":"답","citations":[{"page":3,"quote":"contact information"}]}
        """;

    private static string GeminiReply() => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { parts = new[] { new { text = ResultJson } } } } },
    });

    private AppSettings _settings = new();

    private AiServices Services(HttpMessageHandler handler)
        => new(new SecureKeyStore(Path.Combine(_dir, "secrets.dat")), () => _settings, s => { _settings = s; return true; }, handler);

    private static PdfDocument Open(params string[] pages)
        => PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.CreateText(pages))).ConfigureAwait(false).GetAwaiter().GetResult();

    /// <summary>주 창을 띄우지 않고 만들고, 문서를 탭으로 넣은 뒤 화면 배치를 한 번 한다.</summary>
    private (MainWindow Window, DocTab Tab) Host(PdfDocument doc, AiServices services, string name = "약관.pdf")
    {
        var main = new MainWindow { Ai = services };
        typeof(MainWindow).GetProperty("AnnotationStore", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(main, new PdfAnnotationStore(Path.Combine(_dir, "annotations")));
        var tab = new DocTab { Doc = doc, Path = Path.Combine(_dir, name) };
        Tabs(main).Add(tab);
        Invoke(main, "ShowTab", tab);
        Arrange(main);
        return (main, tab);
    }

    private static void Arrange(MainWindow main)
    {
        var root = (FrameworkElement)main.Content;
        root.Measure(new Size(1200, 800));
        root.Arrange(new Rect(0, 0, 1200, 800));
        root.UpdateLayout();
        WpfTestHost.DoEvents();
    }

    private static TabList<DocTab> Tabs(MainWindow main)
        => (TabList<DocTab>)typeof(MainWindow).GetField("_tabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;

    private static object? Invoke(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    private static T Finish<T>(Task<T> task)
    {
        Finish((Task)task);
        return task.Result;
    }

    private static void Finish(Task task)
    {
        Assert.True(WpfTestHost.PumpUntil(() => task.IsCompleted, 60000), "작업이 끝나지 않았다.");
        task.GetAwaiter().GetResult();
    }

    private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }

    private static string ResultText(MainWindow main)
    {
        var results = (StackPanel)main.AiPanel.FindName("Results");
        return string.Join("\n", Find<TextBlock>(results).Select(t => t.Text));
    }

    private static T Named<T>(FrameworkElement owner, string name) => (T)owner.FindName(name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    [Fact]
    public void Panel_OpensForPdfOnly_AndExplainsWhatIsMissing() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        var fake = new FakeHttp(_ => (200, GeminiReply()));
        var (main, tab) = Host(doc, Services(fake));

        Assert.Equal(Visibility.Collapsed, main.AiPanel.Visibility);
        main.SetAiPanel(true);
        Arrange(main);

        Assert.Equal(Visibility.Visible, main.AiPanel.Visibility);
        Assert.True(main.AiColumn.Width.Value >= 300);
        Assert.Equal("연결 안 됨", Named<TextBlock>(main.AiPanel, "ConnectionText").Text);
        Finish(main.StartAiAsync());
        Assert.Contains("Gemini API 키", tab.Ai.Notice);
        Assert.Empty(fake.Sent);

        main.SetAiPanel(false);
        Assert.Equal(Visibility.Collapsed, main.AiPanel.Visibility);
        Assert.Equal(0, main.AiColumn.Width.Value);
        Invoke(main, "ShowTab", [null]);
        main.SetAiPanel(true);
        Assert.Equal(Visibility.Collapsed, main.AiPanel.Visibility);   // 문서가 없으면 열리지 않는다
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Panel_FitsInsideNarrowWindows_ByFoldingOrShrinkingTheLeftPanel() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        var (main, _) = Host(doc, Services(new FakeHttp(_ => (200, GeminiReply()))));

        // 좁은 창: 왼쪽 패널을 접고 AI 패널을 보인다.
        main.Width = 760;
        main.SetAiPanel(true);
        Assert.Equal(0, main.PanelColumn.Width.Value);
        Assert.True(main.PanelColumn.Width.Value + main.AiColumn.Width.Value + 200 + 8 <= main.Width - 16);

        // 왼쪽 패널을 넓게 끌어 둔 채 작아진 창: 두 패널과 본문이 창 안에 들어간다.
        main.SetAiPanel(false);
        main.Width = 1000;
        typeof(MainWindow).GetField("_panelWidth", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, 600.0);
        main.SetAiPanel(true);
        Assert.True(main.PanelColumn.Width.Value >= 200);
        Assert.True(main.AiColumn.Width.Value >= 300);
        Assert.True(main.PanelColumn.Width.Value + main.AiColumn.Width.Value + 200 + 8 <= main.Width - 16,
            $"왼쪽 {main.PanelColumn.Width.Value}, AI {main.AiColumn.Width.Value}");
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Panel_Summarizes_ShowsBadges_AndKeepsResultsPerTab() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        using var other = Open("Another document with plenty of text inside it.");
        var fake = new FakeHttp(_ => (200, GeminiReply()));
        var services = Services(fake);
        services.Keys.SetGeminiKey(Key);
        services.SetMode("byok");
        var (main, tab) = Host(doc, services);
        main.SetAiPanel(true);

        Finish(main.StartAiAsync());

        Assert.Contains("[PAGE 3]", Assert.Single(fake.Sent).Body);
        Assert.Equal("BYOK 연결됨", Named<TextBlock>(main.AiPanel, "ConnectionText").Text);
        Assert.Contains("약관 요약", ResultText(main));
        Assert.Contains("1-3쪽 기준", ResultText(main));
        var buttons = Find<Button>(Named<StackPanel>(main.AiPanel, "Results")).ToList();
        // 없는 쪽(99)에는 이동 단추를 두지 않는다.
        Assert.Equal([2, 3], buttons.Where(b => b.Content is string s && s.StartsWith("p.")).Select(b => ((AiCitation)b.Tag).Page).Order().ToArray());
        Assert.Equal(2, buttons.Count(b => (string)b.Content == "형광펜"));

        // 다른 탭에는 이 결과가 보이지 않고, 돌아오면 남아 있다.
        var second = new DocTab { Doc = other, Path = Path.Combine(_dir, "다른.pdf") };
        Tabs(main).Add(second);
        Invoke(main, "ShowTab", second);
        Assert.DoesNotContain("약관 요약", ResultText(main));
        Tabs(main).Activate(tab);
        Invoke(main, "ShowTab", tab);
        Assert.Contains("약관 요약", ResultText(main));

        // 방식마다 결과를 따로 둔다.
        tab.Ai.Mode = AiMode.Contract;
        Invoke(main, "RenderAiPanel");
        Assert.DoesNotContain("약관 요약", ResultText(main));
        Finish(main.StartAiAsync());
        Assert.Contains("살펴볼 조항", ResultText(main));
        Assert.Contains("법률 자문이 아니", ResultText(main));
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Panel_DoesNotSend_ScannedOversizedOrIncompleteRequests() => WpfAppHost.Run(() =>
    {
        using var scanned = Open("", "");
        using var large = PdfDocument.OpenAsync(RenderQueue.Shared,
            SamplePdf.WriteTemp(SamplePdf.Create(Enumerable.Repeat((200, 300), PdfTextExtractor.MaxPages + 1).ToArray()), "큰.pdf"))
            .ConfigureAwait(false).GetAwaiter().GetResult();
        var fake = new FakeHttp(_ => (200, GeminiReply()));
        var services = Services(fake);
        services.Keys.SetGeminiKey(Key);
        services.SetMode("byok");

        var (main, tab) = Host(scanned, services);
        main.SetAiPanel(true);
        Finish(main.StartAiAsync());
        Assert.Contains("이미지 기반 PDF는 텍스트 추출이 어렵습니다", tab.Ai.Notice);

        tab.Ai.Mode = AiMode.Qa;
        Invoke(main, "RenderAiPanel");
        Finish(main.StartAiAsync());
        Assert.Equal("질문을 입력해 주세요.", tab.Ai.Notice);

        var big = new DocTab { Doc = large, Path = Path.Combine(_dir, "큰.pdf") };
        Tabs(main).Add(big);
        Invoke(main, "ShowTab", big);
        Finish(main.StartAiAsync());
        Assert.Equal(AiScope.Nearby, big.Ai.Scope);
        Assert.Contains("현재 쪽 주변", big.Ai.Notice);
        Assert.True(Named<RadioButton>(main.AiPanel, "ScopeNearby").IsChecked);

        Named<RadioButton>(main.AiPanel, "ScopeDirect").IsChecked = true;
        Named<TextBox>(main.AiPanel, "FromBox").Text = "9";
        Named<TextBox>(main.AiPanel, "ToBox").Text = "3";
        Finish(main.StartAiAsync());
        Assert.Contains("쪽 범위를", big.Ai.Notice);
        Assert.Empty(fake.Sent);
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Panel_CancelStopsTheRequest_AndErrorsAreShown() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        var slow = new FakeHttp(_ => (200, GeminiReply())) { Delay = TimeSpan.FromSeconds(30) };
        var services = Services(slow);
        services.Keys.SetGeminiKey(Key);
        services.SetMode("byok");
        var (main, tab) = Host(doc, services);
        main.SetAiPanel(true);

        var running = main.StartAiAsync();
        Assert.True(WpfTestHost.PumpUntil(() => slow.Sent.Count == 1));
        Assert.False(Named<Button>(main.AiPanel, "StartButton").IsEnabled);
        Assert.True(Named<Button>(main.AiPanel, "CancelButton").IsEnabled);
        Assert.Equal(Visibility.Visible, Named<StackPanel>(main.AiPanel, "BusyPanel").Visibility);
        Click(Named<Button>(main.AiPanel, "CancelButton"));
        Finish(running);
        Assert.Equal("취소했어요.", tab.Ai.Notice);
        Assert.True(Named<Button>(main.AiPanel, "StartButton").IsEnabled);
        Assert.Empty(tab.Ai.Outcomes);

        main.Ai = Services(new FakeHttp(_ => (429, "{}")));
        Finish(main.StartAiAsync());
        Assert.Contains("사용 한도", ResultText(main));
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Pro_ShowsRemainingCredits_AndUpdatesAfterEachSummary() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        var fake = new FakeHttp(r => r.Url.EndsWith("status", StringComparison.Ordinal)
            ? (200, """{"plan":"pro_monthly","status":"active","credits_used":10,"credits_limit":300,"devices_active":1,"devices_limit":3}""")
            : (200, $$"""{"result":{{ResultJson}},"credits_used":11,"credits_limit":300}"""));
        _settings = new AppSettings { ProServerUrl = "https://pro.example.test" };
        var services = Services(fake);
        services.Keys.SetLicenseKey("DPDF-1111-2222-3333-4444");
        services.SetMode("pro");
        var (main, _) = Host(doc, services);
        var connection = Named<TextBlock>(main.AiPanel, "ConnectionText");

        main.SetAiPanel(true);
        Assert.True(WpfTestHost.PumpUntil(() => connection.Text == "Pro 잔여 290 / 300회"), connection.Text);
        Finish(main.StartAiAsync());

        Assert.Equal("Pro 잔여 289 / 300회", connection.Text);
        Assert.Contains("또또PDF Pro 서버", Named<TextBlock>(main.AiPanel, "PrivacyText").Text);
        main.Pages.SetDocument(null);
    });

    [Fact]
    public void Citation_JumpsToThePage_Highlights_AndSavesAnAnnotation() => WpfAppHost.Run(() =>
    {
        using var doc = Open(Pages);
        var (main, tab) = Host(doc, Services(new FakeHttp(_ => (200, "{}"))));
        var store = new PdfAnnotationStore(Path.Combine(_dir, "annotations"));

        Assert.Equal(CitationJump.Found, Finish(main.JumpToCitationAsync(3, "contact information")));
        Assert.Equal(2, main.Pages.CurrentPage);
        Assert.Equal(2, main.Pages.CitationPage);
        Assert.Empty(store.Load(tab.Path));   // 이동만으로는 남기지 않는다

        Assert.Equal(CitationJump.NotFound, Finish(main.JumpToCitationAsync(1, "전혀 없는 문구를 찾습니다")));
        Assert.Equal(0, main.Pages.CurrentPage);
        Assert.Equal(CitationJump.PageOnly, Finish(main.JumpToCitationAsync(2, "")));
        Assert.Equal(CitationJump.NoDocument, Finish(main.JumpToCitationAsync(4, "x")));

        Assert.True(Finish(main.HighlightCitationAsync(2, "Automatic renewal happens")));
        var saved = Assert.Single(store.Load(tab.Path));
        Assert.Equal(1, saved.Page);
        Assert.NotEmpty(saved.Rects);
        Assert.Single(tab.Marks.Annotations);
        Assert.Contains("형광펜을 칠했어요", main.Toast.Message);

        Assert.True(Finish(main.HighlightCitationAsync(2, "Automatic renewal happens")));   // 두 번 눌러도 하나
        Assert.Single(store.Load(tab.Path));
        Assert.False(Finish(main.HighlightCitationAsync(1, "전혀 없는 문구를 찾습니다")));
        Assert.Single(store.Load(tab.Path));

        main.Pages.Undo();
        Assert.Empty(store.Load(tab.Path));
        main.Pages.SetDocument(null);
        Assert.Equal(-1, main.Pages.CitationPage);
    });

    [Fact]
    public void PlanWindow_SavesTestsAndDeletesTheKey() => WpfAppHost.Run(() =>
    {
        var fake = new FakeHttp(_ => (200, "{}"));
        var services = Services(fake);
        var window = new ProPlanWindow(services);
        var box = Named<PasswordBox>(window, "KeyBox");
        Assert.True(Named<Button>(window, "CloseButton").IsCancel);   // Esc 로 닫힌다
        Assert.False(Named<Button>(window, "DeleteKeyButton").IsEnabled);
        Assert.False(Named<Button>(window, "ActivateButton").IsEnabled);   // 서버 주소가 없으면 준비 중
        Assert.False(Named<Button>(window, "BuyAnnualButton").IsEnabled);
        Assert.Contains("준비 중", Named<TextBlock>(window, "ProState").Text);

        box.Password = "너무 짧은 키";
        Finish(window.SaveKeyAsync());
        Assert.False(services.Keys.HasGeminiKey);

        box.Password = Key;
        Finish(window.TestKeyAsync());
        Assert.Contains("연결에 성공", window.Message);
        Assert.False(services.Keys.HasGeminiKey);   // 시험만으로는 저장하지 않는다

        Finish(window.SaveKeyAsync());
        Assert.Equal(Key, services.Keys.GetGeminiKey());
        Assert.Equal("byok", _settings.AiModeProvider);
        Assert.Equal("", box.Password);
        Assert.DoesNotContain(Key, string.Join("\n", Find<TextBlock>(window).Select(t => t.Text)));

        Finish(window.DeleteKeyAsync());
        Assert.False(services.Keys.HasGeminiKey);
        Assert.Equal("none", _settings.AiModeProvider);
    });

    [Fact]
    public void PlanWindow_ActivatesAndReleasesThisPc() => WpfAppHost.Run(() =>
    {
        _settings = new AppSettings { ProServerUrl = "https://pro.example.test", PaddleCheckoutAnnualUrl = "https://pay.example.test/a" };
        var status = """{"plan":"pro_annual","status":"active","credits_used":0,"credits_limit":300,"devices_active":1,"devices_limit":3}""";
        bool offline = false, full = true;
        var fake = new FakeHttp(r => offline ? throw new HttpRequestException()
            : r.Url.EndsWith("activate", StringComparison.Ordinal) && full ? (403, """{"error":"device_limit_exceeded","devices_limit":3}""")
            : r.Url.EndsWith("deactivate", StringComparison.Ordinal) ? (200, """{"ok":true}""") : (200, status));
        var services = Services(fake);
        var window = new ProPlanWindow(services);
        Assert.True(Named<Button>(window, "BuyAnnualButton").IsEnabled);
        Assert.False(Named<Button>(window, "BuyMonthlyButton").IsEnabled);

        Named<TextBox>(window, "LicenseBox").Text = "dpdf-1111-2222-3333-4444";
        Finish(window.ActivateAsync());
        Assert.Contains("3대", window.Message);
        Assert.False(services.Keys.HasLicenseKey);   // 거절된 키는 저장하지 않는다

        full = false;
        Finish(window.ActivateAsync());
        Assert.Equal("DPDF-1111-2222-3333-4444", services.Keys.GetLicenseKey());
        Assert.Equal("pro", _settings.AiModeProvider);
        Assert.Contains("300 / 300회", Named<TextBlock>(window, "ProState").Text);

        offline = true;
        Finish(window.DeactivateAsync());
        Assert.True(services.Keys.HasLicenseKey);   // 서버에 닿지 않으면 남긴다

        offline = false;
        Finish(window.DeactivateAsync());
        Assert.False(services.Keys.HasLicenseKey);
        Assert.Equal("none", _settings.AiModeProvider);
    });
}

/// <summary>가짜 HTTP. 보낸 주소와 본문을 적는다.</summary>
internal sealed class FakeHttp(Func<FakeHttp.Request, (int Status, string Body)> reply) : HttpMessageHandler
{
    internal sealed record Request(string Url, string Body);

    public List<Request> Sent { get; } = [];
    public TimeSpan Delay { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var sent = new Request(request.RequestUri!.AbsoluteUri,
            request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        lock (Sent) Sent.Add(sent);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken).ConfigureAwait(false);
        var (status, body) = reply(sent);
        return new HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = new StringContent(body) };
    }
}
