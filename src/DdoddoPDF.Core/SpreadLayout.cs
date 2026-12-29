namespace DdoddoPDF.Core;

/// <summary>
/// 두 쪽 보기의 짝짓기. 줄(row) 하나에 쪽이 하나 또는 둘 놓인다. 쪽·줄 번호는 0부터.
/// 표지를 따로 두면 1쪽 / 2-3 / 4-5 …, 아니면 1-2 / 3-4 … 이다.
/// </summary>
public readonly record struct SpreadLayout(int PageCount, bool TwoPage, bool ShowCover)
{
    public int RowCount => PageCount <= 0 ? 0
        : !TwoPage ? PageCount
        : ShowCover ? 1 + PageCount / 2
        : (PageCount + 1) / 2;

    public int RowOf(int page)
    {
        page = Math.Clamp(page, 0, Math.Max(0, PageCount - 1));
        return !TwoPage ? page : ShowCover ? (page + 1) / 2 : page / 2;
    }

    public int FirstPage(int row)
    {
        row = Math.Clamp(row, 0, Math.Max(0, RowCount - 1));
        return !TwoPage ? row : ShowCover ? Math.Max(0, 2 * row - 1) : 2 * row;
    }

    public int PagesInRow(int row)
    {
        if (PageCount <= 0) return 0;
        if (!TwoPage || (ShowCover && row <= 0)) return 1;
        return Math.Min(2, PageCount - FirstPage(row));
    }

    public int LastPage(int row) => FirstPage(row) + PagesInRow(row) - 1;
}
