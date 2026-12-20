using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class AppSettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DdoddoPDF.Tests", Guid.NewGuid().ToString("N"));
    private string StorePath => Path.Combine(_directory, "nested", "settings.json");
    private AppSettingsStore CreateStore() => new(StorePath);

    [Fact]
    public void Load_WhenMissing_ReturnsDefaults()
    {
        var settings = CreateStore().Load();

        Assert.False(settings.ReopenLastDocuments);
        Assert.True(settings.RememberLastPage);
        Assert.Equal(DefaultZoomMode.FitWidth, settings.DefaultZoom);
        Assert.Equal(DefaultViewMode.Continuous, settings.DefaultView);
        Assert.Empty(settings.LastOpenFiles);
        Assert.Equal(160.0, settings.SidePanelWidth);
    }

    [Fact]
    public void Theme_DefaultsToSystemAndRoundTrips()
    {
        var store = CreateStore();
        Assert.Equal(AppThemeMode.System, store.Load().Theme);

        store.Save(new AppSettings { Theme = AppThemeMode.Dark });

        Assert.Equal(AppThemeMode.Dark, store.Load().Theme);
    }

    [Fact]
    public void Save_RoundTripsSettingsAndCreatesParentDirectory()
    {
        var store = CreateStore();
        var expected = new AppSettings
        {
            ReopenLastDocuments = true,
            RememberLastPage = false,
            DefaultZoom = DefaultZoomMode.ActualSize,
            DefaultView = DefaultViewMode.SinglePage,
            LastOpenFiles = ["a.pdf", "b.pdf"],
            SidePanelWidth = 275.5
        };

        store.Save(expected);
        var actual = store.Load();

        Assert.True(actual.ReopenLastDocuments);
        Assert.False(actual.RememberLastPage);
        Assert.Equal(DefaultZoomMode.ActualSize, actual.DefaultZoom);
        Assert.Equal(DefaultViewMode.SinglePage, actual.DefaultView);
        Assert.Equal(expected.LastOpenFiles, actual.LastOpenFiles);
        Assert.Equal(275.5, actual.SidePanelWidth);
        Assert.True(File.Exists(StorePath));
    }

    [Fact]
    public void Load_WhenJsonIsCorrupt_ReturnsDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, "{broken json");

        Assert.Equal(new AppSettings(), CreateStore().Load());
    }

    [Theory]
    [InlineData(20.0, 100.0)]
    [InlineData(700.0, 480.0)]
    public void Save_ClampsSidePanelWidth(double width, double expected)
    {
        var store = CreateStore();
        store.Save(new AppSettings { SidePanelWidth = width });

        Assert.Equal(expected, store.Load().SidePanelWidth);
    }

    [Fact]
    public void Save_RemovesBlankAndCaseInsensitiveDuplicatePaths()
    {
        var store = CreateStore();
        store.Save(new AppSettings { LastOpenFiles = ["a.pdf", " ", "A.PDF", "b.pdf", ""] });

        Assert.Equal(new[] { "a.pdf", "b.pdf" }, store.Load().LastOpenFiles);
    }

    [Fact]
    public void Load_InvalidEnumValuesFallBackIndividually()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, """{"DefaultZoom":"unknown","DefaultView":99,"ReopenLastDocuments":true}""");

        var settings = CreateStore().Load();

        Assert.Equal(DefaultZoomMode.FitWidth, settings.DefaultZoom);
        Assert.Equal(DefaultViewMode.Continuous, settings.DefaultView);
        Assert.True(settings.ReopenLastDocuments);
    }

    [Fact]
    public void Reset_SavesDefaults()
    {
        var store = CreateStore();
        store.Save(new AppSettings { ReopenLastDocuments = true, SidePanelWidth = 400, LastOpenFiles = ["a.pdf"] });

        store.Reset();

        Assert.Equal(new AppSettings(), store.Load());
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
