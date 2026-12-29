using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using DdoddoPDF.Core;
using DdoddoPDF.Tests;

namespace DdoddoPDF.App.Tests;

/// <summary>
/// 화면 점검(직접 켤 때만): 실제 XAML 로 창을 만들어 화면 밖에서 그리고 PNG 로 남긴다.
/// <c>dotnet test tests/DdoddoPDF.App.Tests -e DDODDOPDF_UI_SHOTS=폴더 --filter FullyQualifiedName~UiSmoke</c>
/// 폴더에 sample.pdf 가 있으면 그 문서를 쓴다. 앱 설정·최근 파일은 읽지도 남기지도 않는다.
/// </summary>
[Collection("PixelBufferPool")]
public sealed class Release040UiSmokeTests
{
    [Fact]
    public void UiSmoke_NewScreensLoadAndRender()
    {
        string? dir = Environment.GetEnvironmentVariable("DDODDOPDF_UI_SHOTS");
        if (string.IsNullOrWhiteSpace(dir)) return;   // Application 을 만들므로 평소 시험에는 넣지 않는다
        Directory.CreateDirectory(dir);
        string sample = Path.Combine(dir, "sample.pdf");
        if (!File.Exists(sample))
            sample = SamplePdf.WriteTemp(SamplePdf.CreateText("first page", "second page"));

        WpfTestHost.RunSta(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources = AppResources();
            var doc = Wait(PdfDocument.OpenAsync(RenderQueue.Shared, sample));
            var large = Wait(PdfDocument.OpenAsync(RenderQueue.Shared,
                SamplePdf.WriteTemp(SamplePdf.Create(Enumerable.Repeat((595, 842), 500).ToArray()), "큰 문서.pdf")));
            try
            {
                foreach (var mode in new[] { AppThemeMode.Dark, AppThemeMode.Light })
                {
                    ThemeManager.Apply(mode);
                    string theme = mode.ToString().ToLowerInvariant();
                    ShootMain(doc, dir, theme);
                    Shoot(new TextEditDialog(TextEditKind.Replace, "고칠 문구 예시", 12, MarkStyle.Black, MarkStyle.White, "#FFFFFF"), dir, $"textdialog-{theme}");
                    Shoot(new PrintGuideWindow(@"C:\Users\사용자\Documents\DdoddoPDF_Print", false), dir, $"printguide-{theme}");
                    Shoot(new SettingsWindow(), dir, $"settings-{theme}");
                    Shoot(new HelpWindow(), dir, $"help-{theme}");
                    var opened = new PrintGuideWindow(@"C:\Users\사용자\Documents\DdoddoPDF_Print", true);
                    foreach (var expander in LogicalDescendants(opened).OfType<Expander>()) expander.IsExpanded = true;
                    Shoot(opened, dir, $"printguide-script-{theme}");
                }
                // 통째로 붙여 넣었을 때 실행되는 줄은 추가 하나뿐이어야 한다.
                var commands = PrintGuideWindow.RegisterScript.Split("\r\n").Where(line => !line.StartsWith('#')).ToArray();
                Assert.StartsWith("Add-Printer ", Assert.Single(commands));
                CheckEscapeAndLargeDocument(large);
                CheckOverwriteSave(sample, dir);
            }
            finally
            {
                doc.Dispose();
                large.Dispose();
            }
        });
    }

    /// <summary>주 창의 내용을 화면 밖 창으로 옮겨 그린다(주 창을 띄우면 실행 인자를 열고 설정을 읽는다).</summary>
    private static void ShootMain(PdfDocument doc, string dir, string theme)
    {
        var main = new MainWindow();
        var tab = new DocTab
        {
            Doc = doc, Path = Path.Combine(dir, "sample.pdf"),
            Marks = new PageMarks([],
                [
                    InkStroke.Create(0, InkKind.Pen, MarkStyle.Red, 3,
                        Enumerable.Range(0, 40).Select(i => new NormPoint(0.12 + i * 0.012, 0.56 + Math.Sin(i / 3.0) * 0.02))),
                    InkStroke.Create(0, InkKind.Highlighter, MarkStyle.Yellow, 11, [new(0.1, 0.45), new(0.6, 0.45)]),
                ],
                [
                    TextOverlayEdit.Create(0, TextEditKind.Replace, new NormRect(0.1, 0.62, 0.45, 0.05), "덮어서 고친 문구", 16, MarkStyle.Black, "#FFF8E1"),
                    TextOverlayEdit.Create(0, TextEditKind.Add, new NormRect(0.1, 0.7, 0.5, 0.06), "덧쓴 글: 2026년 12월 30일", 18, MarkStyle.Blue, null),
                ]),
        };
        var root = (FrameworkElement)main.Content;
        main.Content = null;
        var host = Offscreen(new Window { Content = root, Width = 1280, Height = 820, FontFamily = main.FontFamily, FontSize = main.FontSize });
        host.SetResourceReference(Control.BackgroundProperty, "Surface");
        host.SetResourceReference(Control.ForegroundProperty, "Ink");
        host.Show();
        try
        {
            Invoke(main, "ShowTab", tab);
            Invoke(main, "ToggleEditBar");
            Assert.Equal(Visibility.Visible, main.EditBar.Visibility);
            Assert.Equal(EditTool.Pen, main.Pages.Tool);
            main.Pages.SetMode(ZoomMode.FitPage);   // 첫 쪽의 표시가 모두 보이게
            Settle(main.Pages);
            Save(host, Path.Combine(dir, $"main-{theme}.png"));

            var menu = main.BuildToolsMenu();
            menu.Measure(new Size(600, 900));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
            SaveElement(menu, Path.Combine(dir, $"tools-{theme}.png"));
        }
        finally
        {
            main.Pages.SetDocument(null);
            main.Thumbs.SetDocument(null);
            host.Close();
        }
    }

    private static void CheckEscapeAndLargeDocument(PdfDocument large)
    {
        var main = new MainWindow();
        var root = (FrameworkElement)main.Content;
        main.Content = null;
        var host = Offscreen(new Window { Content = root, Width = 1280, Height = 820 });
        host.Show();
        try
        {
            Invoke(main, "ShowTab", new DocTab { Doc = large, Path = "large.pdf" });
            Invoke(main, "ToggleEditBar");

            // Esc: 고른 도구를 내려놓는다.
            var source = PresentationSource.FromVisual(host)!;
            main.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.Equal(EditTool.None, main.Pages.Tool);

            // 큰 문서: 뒤쪽으로 건너뛰고 확대·축소해도 그 자리를 그린다.
            foreach (int page in new[] { 250, 499, 3 })
            {
                main.Pages.GoToPage(page);
                Settle(main.Pages);
                Assert.Equal(page, main.Pages.CurrentPage);
            }
            foreach (double zoom in new[] { 2.0, 0.5, 1.0 })
            {
                main.Pages.SetZoom(zoom);
                Settle(main.Pages);
                Assert.Equal(zoom, main.Pages.Zoom, 3);
            }
        }
        finally
        {
            main.Pages.SetDocument(null);
            main.Thumbs.SetDocument(null);
            host.Close();
        }
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in LogicalDescendants(child)) yield return nested;
        }
    }

    /// <summary>원본 덮어쓰기 전체 흐름: 탭 닫기, 파일 바꾸기, 다시 열기. 문서 복사본에만 쓴다.</summary>
    private static void CheckOverwriteSave(string sample, string dir)
    {
        string target = Path.Combine(dir, "overwrite-target.pdf");
        File.Copy(sample, target, overwrite: true);
        byte[] before = File.ReadAllBytes(target);

        // 촬영 모드로 두면 설정·최근 파일·저장 기록을 남기지 않는다.
        var capturing = typeof(App).GetProperty("CaptureOutputPath", BindingFlags.Static | BindingFlags.NonPublic)!;
        capturing.SetValue(null, Path.Combine(dir, "unused.png"));
        var main = new MainWindow();
        var root = (FrameworkElement)main.Content;
        main.Content = null;
        var host = Offscreen(new Window { Content = root, Width = 1280, Height = 820 });
        host.Show();
        try
        {
            Finish((Task)Invoke(main, "OpenFileAsync", target, -1, null)!);
            var tabs = (TabList<DocTab>)typeof(MainWindow).GetField("_tabs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
            var tab = tabs.Active!;
            int pages = tab.Doc!.PageCount;
            main.Pages.SetMarks(new PageMarks([], [InkStroke.Create(0, InkKind.Pen, MarkStyle.Red, 3, [new(0.2, 0.5), new(0.6, 0.5)])], []));
            tab.Marks = main.Pages.Marks;

            var save = main.SaveEditedToAsync(tab, tab.Path);
            Finish(save);

            Assert.True(save.Result);
            Assert.Equal(1, tabs.Count);
            Assert.NotSame(tab, tabs.Active);
            Assert.Equal(pages, main.Pages.PageCount);
            Assert.Empty(main.Pages.Marks.Ink);   // 파일에 들어갔으므로 겹쳐 그리지 않는다
            Assert.False(before.AsSpan().SequenceEqual(File.ReadAllBytes(target)));
            Assert.Empty(Directory.GetFiles(dir, "*.ddoddo-tmp"));
            tabs.Active!.Doc!.Dispose();
        }
        finally
        {
            main.Pages.SetDocument(null);
            main.Thumbs.SetDocument(null);
            host.Close();
            capturing.SetValue(null, null);
        }
    }

    private static void Finish(Task task)
    {
        Assert.True(WpfTestHost.PumpUntil(() => task.IsCompleted, 60000), "작업이 끝나지 않았다.");
        task.GetAwaiter().GetResult();
    }

    private static void Shoot(Window window, string dir, string name)
    {
        Offscreen(window).Show();
        try
        {
            Pump(300);
            Save(window, Path.Combine(dir, name + ".png"));
        }
        finally { window.Close(); }
    }

    private static Window Offscreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -32000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        return window;
    }

    private static void Settle(PagesView view)
    {
        Pump(200);
        Assert.True(WpfTestHost.PumpUntil(() => !view.HasPendingRender), "쪽 그리기가 끝나지 않았다.");
        Pump(500);
    }

    private static void Pump(int ms)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        WpfTestHost.PumpUntil(() => watch.ElapsedMilliseconds >= ms);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    // 창의 첫 자식은 바탕색까지 칠한 안쪽 영역이다.
    private static void Save(Window window, string path) => SaveElement((FrameworkElement)VisualTreeHelper.GetChild(window, 0), path);

    private static void SaveElement(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static object? Invoke(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    private static T Wait<T>(Task<T> task) => task.ConfigureAwait(false).GetAwaiter().GetResult();

    /// <summary>App.xaml 의 리소스만 읽는다(App 을 만들면 시작 처리가 돌아 창이 뜬다).</summary>
    private static ResourceDictionary AppResources()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        string? file = null;
        foreach (string start in new[] { Environment.CurrentDirectory, root.FullName, SourceDirectory() })
        {
            for (var d = new DirectoryInfo(start); d != null && file == null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, "src", "DdoddoPDF.App", "App.xaml");
                if (File.Exists(candidate)) file = candidate;
            }
            if (file != null) break;
        }
        Assert.NotNull(file);

        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var dictionary = XDocument.Load(file!).Root!.Element(ui + "Application.Resources")!.Element(ui + "ResourceDictionary")!;
        dictionary.Element(ui + "ResourceDictionary.MergedDictionaries")?.Remove();
        dictionary.SetAttributeValue(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml");

        var baseUri = new Uri("pack://application:,,,/DdoddoPDF;component/");
        var parsed = (ResourceDictionary)XamlReader.Parse(dictionary.ToString(), new ParserContext { BaseUri = baseUri });
        parsed.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(baseUri, "Controls.xaml") });
        return parsed;
    }

    private static string SourceDirectory([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
