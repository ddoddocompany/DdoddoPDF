using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class RecentFilesStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DdoddoPDF.Tests", Guid.NewGuid().ToString("N"));
    private string StorePath => Path.Combine(_directory, "recent.json");
    private RecentFilesStore CreateStore(int maxItems = 10) => new(StorePath, maxItems);

    [Fact]
    public void Load_WhenEmpty_ReturnsEmptyList() => Assert.Empty(CreateStore().Load());

    [Fact]
    public void RecordOpen_AddsEntriesInMostRecentOrder()
    {
        var store = CreateStore();
        store.RecordOpen(Path.Combine(_directory, "older.pdf"), 3);
        store.RecordOpen(Path.Combine(_directory, "newer.pdf"), 5);

        var entries = store.Load();
        Assert.Equal("newer.pdf", Path.GetFileName(entries[0].FilePath));
        Assert.Equal(5, entries[0].LastPage);
        Assert.Equal("older.pdf", Path.GetFileName(entries[1].FilePath));
        Assert.All(entries, entry => Assert.True(Path.IsPathFullyQualified(entry.FilePath)));
    }

    [Fact]
    public void RecordOpen_RemovesDuplicateAbsolutePathCaseInsensitively()
    {
        var store = CreateStore();
        var path = Path.Combine(_directory, "same.pdf");
        store.RecordOpen(path);
        var relativePath = Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(_directory, ".", "same.pdf"));
        store.RecordOpen(relativePath);
        store.RecordOpen(path.ToUpperInvariant());

        Assert.Single(store.Load());
    }

    [Fact]
    public void RecordOpen_TrimsToMaximumItems()
    {
        var store = CreateStore();
        for (var i = 0; i < 12; i++)
            store.RecordOpen(Path.Combine(_directory, $"{i}.pdf"));

        var entries = store.Load();
        Assert.Equal(10, entries.Count);
        Assert.Equal("11.pdf", Path.GetFileName(entries[0].FilePath));
        Assert.DoesNotContain(entries, entry => Path.GetFileName(entry.FilePath) == "0.pdf");
    }

    [Fact]
    public void Load_WhenJsonIsCorrupt_ReturnsEmptyAndCanRecover()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(StorePath, "{broken json");
        var store = CreateStore();

        Assert.Empty(store.Load());
        store.RecordOpen(Path.Combine(_directory, "recovered.pdf"));
        Assert.Single(store.Load());
    }

    [Fact]
    public void PruneMissingFiles_RemovesOnlyMissingEntries()
    {
        Directory.CreateDirectory(_directory);
        var present = Path.Combine(_directory, "present.pdf");
        File.WriteAllText(present, "pdf");
        var store = CreateStore();
        store.RecordOpen(Path.Combine(_directory, "missing.pdf"));
        store.RecordOpen(present);

        Assert.Equal(1, store.PruneMissingFiles());
        Assert.Single(store.Load());
        Assert.Equal(present, store.Load()[0].FilePath);
    }

    [Fact]
    public void RemoveAndClear_UpdateStoredEntries()
    {
        var store = CreateStore();
        var first = Path.Combine(_directory, "first.pdf");
        store.RecordOpen(first);
        store.RecordOpen(Path.Combine(_directory, "second.pdf"));

        store.Remove(first);
        Assert.Single(store.Load());
        store.Clear();
        Assert.Empty(store.Load());
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
