using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DdoddoPDF.App.Services;
using DdoddoPDF.Core;
using DdoddoPDF.Core.Ai;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>
/// v1.0.0 화면 점검(직접 켤 때만): AI 패널의 결과·진행·오류 상태와 플랜 창을 밝게·어둡게 PNG 로 남긴다.
/// <c>dotnet test tests/DdoddoPDF.App.Tests -e DDODDOPDF_UI_SHOTS=폴더 --filter FullyQualifiedName~UiShots</c>
/// 요약 글은 이 파일에 적어 둔 예시이며 서버를 부르지 않는다.
/// </summary>
[Collection("PixelBufferPool")]
public sealed class Release100UiShots
{
    private static readonly string Reply = JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { parts = new[] { new { text = """
            {"title":"정기 이용 계약서 요약 (긴 제목이 패널 안에서 줄을 바꾸는지 확인)",
             "tldr":["이용 기간은 1년이고 따로 알리지 않으면 같은 조건으로 다시 1년 연장돼요.","중간에 해지하면 남은 금액의 30%를 위약금으로 내야 해요.","장애 보상은 한 달 이용료를 넘지 않아요."],
             "bullets":[{"text":"해지하려면 끝나기 30일 전까지 서면으로 알려야 해요.","page":2,"quote":"Automatic renewal happens"},
                        {"text":"연락처와 담당 부서는 마지막 쪽에 있어요.","page":3,"quote":"contact information"}],
             "risks":[{"level":"info","title":"관할 법원","detail":"본점 소재지 법원으로 정해져 있어요.","page":3,"quote":"contact information"},
                      {"level":"high","title":"자동 갱신","detail":"알리지 않으면 1년씩 계속 연장돼요. 해지 기한을 달력에 적어 두세요.","page":2,"quote":"unless cancelled"},
                      {"level":"medium","title":"책임 제한","detail":"손해가 커도 한 달 이용료까지만 보상해요.","page":1,"quote":"service terms"},
                      {"level":"medium","title":"개인정보 처리 위탁 조항 없음","detail":"맡기는 업체가 적혀 있지 않아요.","page":0,"quote":""}],
             "answer":"","citations":[]}
            """ } } } } },
    });

    [Fact]
    public void UiShots_AiPanelAndPlanWindow()
    {
        string? dir = Environment.GetEnvironmentVariable("DDODDOPDF_UI_SHOTS");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        string work = Path.Combine(Path.GetTempPath(), "ddoddopdf-shots-" + Guid.NewGuid().ToString("N"));

        WpfAppHost.Run(() =>
        {
            var settings = new AppSettings { AiModeProvider = "byok" };
            var keys = new SecureKeyStore(Path.Combine(work, "secrets.dat"));
            keys.SetGeminiKey("AIzaExampleKeyForScreenshots000000");
            var fake = new FakeHttp(_ => (200, Reply));
            var services = new AiServices(keys, () => settings, s => { settings = s; return true; }, fake);
            var doc = PdfDocument.OpenAsync(RenderQueue.Shared, SamplePdf.WriteTemp(SamplePdf.CreateText(
                "The first page explains the service terms.",
                "Automatic renewal happens every year unless cancelled.",
                "The third page lists the contact information here."))).ConfigureAwait(false).GetAwaiter().GetResult();
            try
            {
                foreach (var theme in new[] { AppThemeMode.Dark, AppThemeMode.Light })
                {
                    ThemeManager.Apply(theme);
                    string name = theme.ToString().ToLowerInvariant();
                    ShootPanel(doc, services, dir, name);

                    Shoot(new ProPlanWindow(services), dir, $"plan-byok-{name}");
                    // 주소를 채웠을 때의 Pro 탭(활성화·결제 단추가 켜진 모습).
                    var ready = settings with { ProServerUrl = "https://pro.example.test", PaddleCheckoutAnnualUrl = "https://pay.example.test/a", PaddleCheckoutMonthlyUrl = "https://pay.example.test/m" };
                    var pro = new ProPlanWindow(new AiServices(keys, () => ready, _ => true, fake));
                    ((TabControl)pro.FindName("Tabs")).SelectedIndex = 1;
                    Shoot(pro, dir, $"plan-pro-{name}");
                    var waiting = new ProPlanWindow(new AiServices(keys, () => settings, _ => true, fake));
                    ((TabControl)waiting.FindName("Tabs")).SelectedIndex = 1;
                    Shoot(waiting, dir, $"plan-pro-notready-{name}");
                }
            }
            finally
            {
                doc.Dispose();
                Directory.Delete(work, recursive: true);
            }
        });
    }

    private static void ShootPanel(PdfDocument doc, AiServices services, string dir, string theme)
    {
        var main = new MainWindow { Ai = services };
        typeof(MainWindow).GetProperty("AnnotationStore", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(main, new PdfAnnotationStore(Path.Combine(Path.GetTempPath(), "ddoddopdf-shots-annotations")));
        var root = (FrameworkElement)main.Content;
        main.Content = null;
        var host = new Window
        {
            Content = root, Width = 1280, Height = 820, FontFamily = main.FontFamily, FontSize = main.FontSize,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false,
        };
        host.SetResourceReference(Control.BackgroundProperty, "Surface");
        host.SetResourceReference(Control.ForegroundProperty, "Ink");
        host.Show();
        try
        {
            var tab = new DocTab { Doc = doc, Path = "정기 이용 계약서.pdf" };
            ((TabList<DocTab>)typeof(MainWindow).GetField("_tabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!).Add(tab);
            typeof(MainWindow).GetMethod("ShowTab", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [tab]);
            main.SetAiPanel(true);
            Shot("panel-empty");

            tab.Ai.Mode = AiMode.Contract;
            Finish(main.StartAiAsync());
            var scroll = (ScrollViewer)main.AiPanel.FindName("ResultScroll");
            Finish(main.JumpToCitationAsync(2, "unless cancelled"));
            Shot("panel-contract");
            scroll.ScrollToEnd();
            Shot("panel-contract-end");

            tab.Ai.Mode = AiMode.Summary;
            Finish(main.StartAiAsync());
            scroll.ScrollToTop();
            Shot("panel-summary");

            // 직접 입력 + 질문 칸 + 진행 중
            tab.Ai.Mode = AiMode.Qa;
            tab.Ai.Scope = AiScope.Direct;
            tab.Ai.From = "1";
            tab.Ai.To = "3";
            tab.Ai.Question = "중간에 해지하면 위약금이 있나요?";
            tab.Ai.Running = new CancellationTokenSource();
            tab.Ai.RunningMode = AiMode.Qa;
            tab.Ai.Busy = "1-3쪽을 보냈어요. 답을 기다리는 중 (최대 1분)";
            Invoke(main, "RenderAiPanel");
            Shot("panel-busy");
            tab.Ai.Running = null;
            tab.Ai.Notice = "이미지 기반 PDF는 텍스트 추출이 어렵습니다. 글자를 끌어서 고를 수 있는 PDF에서 써 주세요. (전송하지 않았어요)";
            Invoke(main, "RenderAiPanel");
            Shot("panel-notice");

            // 좁은 창. 내용만 옮겨 띄운 상태라 창 너비를 함께 바꾸고 패널을 다시 연다.
            main.Width = host.Width = 760;
            main.Height = host.Height = 560;
            main.SetAiPanel(false);
            main.SetAiPanel(true);
            Shot("panel-narrow");
        }
        finally
        {
            main.Pages.SetDocument(null);
            main.Thumbs.SetDocument(null);
            host.Close();
        }

        void Shot(string name)
        {
            Pump(500);
            Save(host, Path.Combine(dir, $"{name}-{theme}.png"));
        }
    }

    private static void Invoke(object target, string method)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null);

    private static void Finish(Task task)
    {
        Assert.True(WpfTestHost.PumpUntil(() => task.IsCompleted, 60000), "작업이 끝나지 않았다.");
        task.GetAwaiter().GetResult();
    }

    private static void Pump(int ms)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        WpfTestHost.PumpUntil(() => watch.ElapsedMilliseconds >= ms);
    }

    private static void Shoot(Window window, string dir, string name)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -32000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        try
        {
            Pump(300);
            Save(window, Path.Combine(dir, name + ".png"));
        }
        finally { window.Close(); }
    }

    private static void Save(Window window, string path)
    {
        var element = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
