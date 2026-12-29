namespace DdoddoPDF.Core;

/// <summary>실행 취소·다시 실행. 바꾸기 전 상태를 통째로 들고 있는다(상태는 바뀌지 않는 목록이라 값이 싸다).</summary>
public sealed class EditHistory<T>(int limit = 100) where T : class
{
    private readonly LinkedList<T> _undo = new();
    private readonly Stack<T> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>바꾸기 직전 상태를 적는다. 새로 바꾸면 다시 실행 목록은 비워진다.</summary>
    public void Push(T before)
    {
        _undo.AddLast(before);
        while (_undo.Count > limit) _undo.RemoveFirst();
        _redo.Clear();
    }

    public T? Undo(T current)
    {
        if (_undo.Last is not { } last) return null;
        _undo.RemoveLast();
        _redo.Push(current);
        return last.Value;
    }

    public T? Redo(T current)
    {
        if (!_redo.TryPop(out var next)) return null;
        _undo.AddLast(current);
        return next;
    }

    public void Clear() { _undo.Clear(); _redo.Clear(); }
}
