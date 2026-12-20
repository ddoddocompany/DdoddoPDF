using System.Text.Json;

namespace DdoddoPDF.Core;

/// <summary>A recently opened PDF and its last reading position.</summary>
public sealed record RecentFileEntry(string FilePath, DateTimeOffset LastOpenedUtc, int LastPage = 1);

/// <summary>Persists the most recently opened PDF files for the current user.</summary>
public sealed class RecentFilesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storeFilePath;
    private readonly int _maxItems;

    public RecentFilesStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DdoddoPDF",
            "recent.json"))
    {
    }

    public RecentFilesStore(string storeFilePath, int maxItems = 10)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeFilePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxItems);
        _storeFilePath = Path.GetFullPath(storeFilePath);
        _maxItems = maxItems;
    }

    public IReadOnlyList<RecentFileEntry> Load()
    {
        if (!File.Exists(_storeFilePath))
            return Array.Empty<RecentFileEntry>();

        try
        {
            var entries = JsonSerializer.Deserialize<List<RecentFileEntry>>(
                File.ReadAllText(_storeFilePath), JsonOptions);
            return (entries ?? []).OrderByDescending(entry => entry.LastOpenedUtc).ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<RecentFileEntry>();
        }
        catch (NotSupportedException)
        {
            return Array.Empty<RecentFileEntry>();
        }
    }

    public void RecordOpen(string filePath, int lastPage = 1)
    {
        var fullPath = Path.GetFullPath(filePath);
        var entries = Load()
            .Where(entry => !PathEquals(entry.FilePath, fullPath))
            .ToList();
        entries.Insert(0, new RecentFileEntry(fullPath, DateTimeOffset.UtcNow, Math.Max(1, lastPage)));
        Save(entries.Take(_maxItems).ToList());
    }

    public void Remove(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        Save(Load().Where(entry => !PathEquals(entry.FilePath, fullPath)).ToList());
    }

    public void Clear() => Save([]);

    public int PruneMissingFiles()
    {
        var entries = Load();
        var existing = entries.Where(entry => File.Exists(entry.FilePath)).ToList();
        var removed = entries.Count - existing.Count;
        if (removed > 0)
            Save(existing);
        return removed;
    }

    private void Save(List<RecentFileEntry> entries)
    {
        var directory = Path.GetDirectoryName(_storeFilePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = _storeFilePath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(entries, JsonOptions));
            File.Move(tempPath, _storeFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static bool PathEquals(string left, string right) =>
        string.Equals(Path.GetFullPath(left), right, StringComparison.OrdinalIgnoreCase);
}
