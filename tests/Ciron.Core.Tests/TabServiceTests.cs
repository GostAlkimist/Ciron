using Ciron.Core.Tabs;

namespace Ciron.Core.Tests;

/// <summary>Open, close, switch and reopen tabs; one container per tab (RF-PES-01, RF-PES-02, RF-PES-04).</summary>
public class TabServiceTests
{
    [Fact]
    public void Open_CreatesEngineInItsOwnContainerAndActivatesIt()
    {
        var factory = new FakeEngineFactory();
        var tabs = new TabService(factory);

        var a = tabs.Open();
        var b = tabs.Open();

        Assert.Equal(2, tabs.Tabs.Count);
        Assert.Same(b, tabs.Active);
        Assert.NotEqual(a.ContainerId, b.ContainerId);
        Assert.Equal([a.ContainerId, b.ContainerId], factory.Created.Select(e => e.ContainerId));
    }

    [Fact]
    public void Open_WhenIsolationIsUnavailable_Refuses()
    {
        var tabs = new TabService(new FakeEngineFactory { IsolationUnavailableReason = "sin aislamiento" });

        Assert.Throws<InvalidOperationException>(() => tabs.Open());
        Assert.Empty(tabs.Tabs);
    }

    [Fact]
    public void Open_ThirtyTabs_AllStayOpen()
    {
        var tabs = new TabService(new FakeEngineFactory());

        for (var i = 0; i < 30; i++)
        {
            tabs.Open();
        }

        Assert.Equal(30, tabs.Tabs.Count);
        Assert.Equal(30, tabs.Tabs.Select(t => t.ContainerId).Distinct().Count());
    }

    [Fact]
    public void Activate_SwitchesTabAndRaisesActiveChanged()
    {
        var tabs = new TabService(new FakeEngineFactory());
        var a = tabs.Open();
        tabs.Open();
        var raised = 0;
        tabs.ActiveChanged += (_, _) => raised++;

        tabs.Activate(a);
        tabs.Activate(a);

        Assert.Same(a, tabs.Active);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task CloseAsync_DestroysContainerAndActivatesNeighbour()
    {
        var factory = new FakeEngineFactory();
        var tabs = new TabService(factory);
        var a = tabs.Open();
        var b = tabs.Open();
        var c = tabs.Open();
        tabs.Activate(b);

        await tabs.CloseAsync(b);

        Assert.True(factory.Created[1].Disposed);
        Assert.Equal([a, c], tabs.Tabs);
        Assert.Same(c, tabs.Active);
    }

    [Fact]
    public async Task CloseAsync_LastTab_LeavesNoActiveTab()
    {
        var tabs = new TabService(new FakeEngineFactory());
        var only = tabs.Open();

        await tabs.CloseAsync(only);

        Assert.Null(tabs.Active);
        Assert.Empty(tabs.Tabs);
    }

    [Fact]
    public async Task TakeLastClosed_ReturnsAddressesNewestFirst_UpToTen()
    {
        var factory = new FakeEngineFactory();
        var tabs = new TabService(factory);
        for (var i = 0; i < 12; i++)
        {
            var tab = tabs.Open();
            factory.Created[^1].CurrentUri = new Uri($"https://sitio{i}.example/");
            await tabs.CloseAsync(tab);
        }

        var reopened = new List<Uri>();
        while (tabs.TakeLastClosed() is { } uri)
        {
            reopened.Add(uri);
        }

        Assert.Equal(TabService.MaxClosedTabs, reopened.Count);
        Assert.Equal(new Uri("https://sitio11.example/"), reopened[0]);
        Assert.Equal(new Uri("https://sitio2.example/"), reopened[^1]);
        Assert.False(tabs.CanReopenClosed);
    }

    [Fact]
    public async Task CloseAllAsync_DestroysEveryContainerAndForgetsClosedTabs()
    {
        var factory = new FakeEngineFactory();
        var tabs = new TabService(factory);
        var first = tabs.Open();
        factory.Created[0].CurrentUri = new Uri("https://a.example/");
        await tabs.CloseAsync(first);
        tabs.Open();
        tabs.Open();

        await tabs.CloseAllAsync();

        Assert.All(factory.Created, e => Assert.True(e.Disposed));
        Assert.Empty(tabs.Tabs);
        Assert.False(tabs.CanReopenClosed);
    }
}
