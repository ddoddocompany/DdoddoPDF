using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;

namespace DdoddoPDF.App.Tests;

/// <summary>
/// 주 창처럼 앱 리소스가 있어야 만들어지는 화면의 시험용. <see cref="Application"/> 은 프로세스에 하나뿐이라
/// STA 스레드 하나를 띄워 두고 거기서 실행한다. 창을 만드는 시험은 모두 같은 collection 에 둔다.
/// </summary>
internal static class WpfAppHost
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    public static void Run(Action body)
    {
        var operation = Ui.Value.InvokeAsync(body);
        if (operation.Wait(TimeSpan.FromSeconds(120)) != DispatcherOperationStatus.Completed
            && operation.Status != DispatcherOperationStatus.Completed)
            throw new TimeoutException("화면 시험이 120초 안에 끝나지 않았다.");
        operation.Task.GetAwaiter().GetResult();
    }

    private static Dispatcher Start()
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = AppResources();
                // 다른 STA 스레드의 화면 시험도 Application.Current 를 보므로 색을 얼려 둔다.
                Freeze(app.Resources);
            }
            catch (Exception ex) { error = ex; }
            ready.Set();
            if (error == null) Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (error != null) throw new InvalidOperationException("화면 시험 준비에 실패했다.", error);
        return dispatcher!;
    }

    private static void Freeze(ResourceDictionary resources)
    {
        foreach (var merged in resources.MergedDictionaries) Freeze(merged);
        foreach (var key in resources.Keys.Cast<object>().ToList())
            if (resources[key] is Freezable { CanFreeze: true, IsFrozen: false } freezable) freezable.Freeze();
    }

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
        // App.xaml 의 {StaticResource} 가 Controls.xaml 을 볼 필요는 없어 뒤에 붙인다.
        var parsed = (ResourceDictionary)XamlReader.Parse(dictionary.ToString(), new ParserContext { BaseUri = baseUri });
        parsed.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(baseUri, "Controls.xaml") });
        return parsed;
    }

    private static string SourceDirectory([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
