namespace DdoddoPDF.Core;

/// <summary>열린 문서 탭의 순서와 활성 탭을 관리한다. 화면과 무관하게 시험할 수 있다.</summary>
public sealed class TabList<T> where T : class
{
    private readonly List<T> _items = [];
    private readonly Func<T, string> _pathOf;

    public TabList(Func<T, string> pathOf) => _pathOf = pathOf;

    public IReadOnlyList<T> Items => _items;
    public int Count => _items.Count;
    public T? Active { get; private set; }

    /// <summary>대소문자를 무시한 전체 경로 비교용 키.</summary>
    public static string NormalizePath(string path) => Path.GetFullPath(path).ToUpperInvariant();

    public T? FindByPath(string path)
    {
        string key = NormalizePath(path);
        return _items.FirstOrDefault(t => NormalizePath(_pathOf(t)) == key);
    }

    /// <summary>새 탭을 맨 끝에 더하고 활성으로 만든다.</summary>
    public void Add(T tab)
    {
        _items.Add(tab);
        Active = tab;
    }

    public bool Activate(T tab)
    {
        if (!_items.Contains(tab)) return false;
        Active = tab;
        return true;
    }

    /// <summary>탭을 닫는다. 닫은 탭이 활성이면 오른쪽(없으면 왼쪽) 탭이 활성이 된다.</summary>
    public bool Close(T tab)
    {
        int i = _items.IndexOf(tab);
        if (i < 0) return false;
        _items.RemoveAt(i);
        if (ReferenceEquals(Active, tab))
            Active = _items.Count == 0 ? null : _items[Math.Min(i, _items.Count - 1)];
        return true;
    }

    /// <summary>다음(+1)·이전(-1) 탭으로 돌려 가며 옮긴다. 탭이 없으면 null.</summary>
    public T? Cycle(int direction)
    {
        if (_items.Count == 0 || Active == null) return null;
        int i = _items.IndexOf(Active);
        Active = _items[((i + direction) % _items.Count + _items.Count) % _items.Count];
        return Active;
    }
}
