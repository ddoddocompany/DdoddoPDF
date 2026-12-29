namespace DdoddoPDF.Core;

/// <summary>
/// 항목마다 바이트 크기를 매겨 합계가 예산을 넘지 않게 하는 LRU 캐시. 가장 오래 안 쓴 것부터 버린다.
/// 화면 스레드에서만 쓰는 것을 전제로 하므로 잠금이 없다.
/// </summary>
public sealed class ByteBudgetLruCache<TKey, TValue> where TKey : notnull
{
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map = [];
    private readonly LinkedList<Entry> _order = new();   // 앞쪽이 가장 오래된 것
    private readonly Action<TKey, TValue>? _onEvict;

    private readonly record struct Entry(TKey Key, TValue Value, long Bytes);

    public ByteBudgetLruCache(long budgetBytes, Action<TKey, TValue>? onEvict = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        BudgetBytes = budgetBytes;
        _onEvict = onEvict;
    }

    public long BudgetBytes { get; private set; }
    public long TotalBytes { get; private set; }
    public int Count => _map.Count;

    /// <summary>키 목록(오래된 것부터). 시험·정리용.</summary>
    public IEnumerable<TKey> Keys => _order.Select(e => e.Key).ToList();

    /// <summary>찾으면 가장 최근에 쓴 것으로 올린다.</summary>
    public bool TryGet(TKey key, out TValue value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddLast(node);
            value = node.Value.Value;
            return true;
        }
        value = default!;
        return false;
    }

    public bool Contains(TKey key) => _map.ContainsKey(key);

    /// <summary>넣는다. 같은 키가 있으면 바꾼다. 예산보다 큰 항목은 넣지 않는다(false).</summary>
    public bool Put(TKey key, TValue value, long bytes)
    {
        Remove(key, notify: false);
        if (bytes > BudgetBytes) return false;
        var node = _order.AddLast(new Entry(key, value, bytes));
        _map[key] = node;
        TotalBytes += bytes;
        Trim();
        return true;
    }

    public bool Remove(TKey key) => Remove(key, notify: true);

    private bool Remove(TKey key, bool notify)
    {
        if (!_map.Remove(key, out var node)) return false;
        _order.Remove(node);
        TotalBytes -= node.Value.Bytes;
        if (notify) _onEvict?.Invoke(node.Value.Key, node.Value.Value);
        return true;
    }

    /// <summary>조건에 맞는 항목을 모두 뺀다.</summary>
    public int RemoveWhere(Func<TKey, bool> predicate)
    {
        int n = 0;
        foreach (var key in Keys)
            if (predicate(key) && Remove(key, notify: true)) n++;
        return n;
    }

    public void SetBudget(long budgetBytes)
    {
        BudgetBytes = Math.Max(0, budgetBytes);
        Trim();
    }

    public void Clear()
    {
        foreach (var key in Keys) Remove(key, notify: true);
    }

    private void Trim()
    {
        while (TotalBytes > BudgetBytes && _order.First is { } oldest)
            Remove(oldest.Value.Key, notify: true);
    }
}
