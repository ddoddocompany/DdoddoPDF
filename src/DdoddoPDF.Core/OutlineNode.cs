namespace DdoddoPDF.Core;

/// <summary>목차 항목 하나. PageIndex 는 0부터이며, 이동할 곳이 없으면 -1.</summary>
public sealed class OutlineNode
{
    public required string Title { get; init; }
    public required int PageIndex { get; init; }
    public required IReadOnlyList<OutlineNode> Children { get; init; }

    /// <summary>처음 펼쳐 둘지. 화면에서 접고 펴면 바뀐다.</summary>
    public bool IsExpanded { get; set; }
}
