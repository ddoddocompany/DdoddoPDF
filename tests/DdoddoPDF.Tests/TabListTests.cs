using DdoddoPDF.Core;

namespace DdoddoPDF.Tests;

public sealed class TabListTests
{
    private sealed record Tab(string Path);

    private static TabList<Tab> Make(params string[] paths)
    {
        var list = new TabList<Tab>(t => t.Path);
        foreach (var p in paths) list.Add(new Tab(p));
        return list;
    }

    [Fact]
    public void Add_ActivatesNewTab()
    {
        var list = Make(@"C:\a.pdf", @"C:\b.pdf");
        Assert.Equal(@"C:\b.pdf", list.Active!.Path);
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void FindByPath_IgnoresCase()
    {
        var list = Make(@"C:\Docs\A.pdf");
        Assert.NotNull(list.FindByPath(@"c:\docs\a.PDF"));
        Assert.Null(list.FindByPath(@"C:\Docs\B.pdf"));
    }

    [Fact]
    public void Close_ActiveTab_ActivatesRightNeighborThenLeft()
    {
        var list = Make(@"C:\a.pdf", @"C:\b.pdf", @"C:\c.pdf");
        list.Activate(list.Items[1]);
        list.Close(list.Active!);
        Assert.Equal(@"C:\c.pdf", list.Active!.Path);
        list.Close(list.Active!);
        Assert.Equal(@"C:\a.pdf", list.Active!.Path);
        list.Close(list.Active!);
        Assert.Null(list.Active);
        Assert.Equal(0, list.Count);
    }

    [Fact]
    public void Close_InactiveTab_KeepsActive()
    {
        var list = Make(@"C:\a.pdf", @"C:\b.pdf");
        var active = list.Active;
        list.Close(list.Items[0]);
        Assert.Same(active, list.Active);
    }

    [Fact]
    public void Cycle_WrapsBothDirections()
    {
        var list = Make(@"C:\a.pdf", @"C:\b.pdf", @"C:\c.pdf");
        Assert.Equal(@"C:\a.pdf", list.Cycle(+1)!.Path);
        Assert.Equal(@"C:\c.pdf", list.Cycle(-1)!.Path);
    }

    [Fact]
    public void Cycle_WhenEmpty_ReturnsNull() => Assert.Null(Make().Cycle(+1));

    [Fact]
    public void Activate_UnknownTab_ReturnsFalse()
    {
        var list = Make(@"C:\a.pdf");
        Assert.False(list.Activate(new Tab(@"C:\x.pdf")));
    }
}
