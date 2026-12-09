using Ciron.Core.Sites;
using Ciron.Engine;

namespace Ciron.Core.Tests;

/// <summary>Location, camera and microphone are denied unless granted to that site (RF-ESC-14).</summary>
public class SitePermissionTests
{
    private static readonly Uri Site = new("https://mapas.example/ruta?x=1");

    [Fact]
    public void NothingIsGrantedByDefault()
    {
        var store = new SitePermissionStore();

        Assert.All(Enum.GetValues<SitePermission>(), p => Assert.False(store.IsGranted(Site, p)));
        Assert.Empty(store.Snapshot());
    }

    [Fact]
    public void Grant_AppliesToThatHostAndPermissionOnly()
    {
        var store = new SitePermissionStore();

        store.Set(Site, SitePermission.Location, granted: true);

        Assert.True(store.IsGranted(new Uri("https://MAPAS.example/otra"), SitePermission.Location));
        Assert.False(store.IsGranted(Site, SitePermission.Camera));
        Assert.False(store.IsGranted(new Uri("https://sub.mapas.example/"), SitePermission.Location));
        Assert.False(store.IsGranted(new Uri("https://otro.example/"), SitePermission.Location));
    }

    [Theory]
    [InlineData("http://mapas.example/")]
    [InlineData("about:blank")]
    [InlineData("data:text/html,x")]
    [InlineData(null)]
    public void InsecureOrOpaqueOrigins_CanNeverHoldPermissions(string? origin)
    {
        var store = new SitePermissionStore();
        var uri = origin is null ? null : new Uri(origin);

        Assert.False(store.Set(uri, SitePermission.Camera, granted: true));
        Assert.False(store.IsGranted(uri, SitePermission.Camera));
    }

    [Fact]
    public void AreAllGranted_NeedsEveryRequestedPermission()
    {
        var store = new SitePermissionStore();
        store.Set(Site, SitePermission.Camera, granted: true);

        Assert.True(store.AreAllGranted(Site, [SitePermission.Camera]));
        Assert.False(store.AreAllGranted(Site, [SitePermission.Camera, SitePermission.Microphone]));
        Assert.False(store.AreAllGranted(Site, []));
    }

    [Fact]
    public void Revoke_RemovesTheGrant_AndRaisesChanged()
    {
        var store = new SitePermissionStore();
        var changes = 0;
        store.Changed += (_, _) => changes++;
        store.Set(Site, SitePermission.Microphone, granted: true);

        store.Set(Site, SitePermission.Microphone, granted: false);

        Assert.False(store.IsGranted(Site, SitePermission.Microphone));
        Assert.Empty(store.Snapshot());
        Assert.Equal(2, changes);
    }

    [Fact]
    public void SnapshotAndLoad_RoundTrip()
    {
        var store = new SitePermissionStore();
        store.Set(Site, SitePermission.Location, granted: true);
        store.Set(Site, SitePermission.Camera, granted: true);
        var copy = new SitePermissionStore();

        copy.Load(store.Snapshot());

        Assert.True(copy.IsGranted(Site, SitePermission.Location));
        Assert.True(copy.IsGranted(Site, SitePermission.Camera));
        Assert.False(copy.IsGranted(Site, SitePermission.Microphone));
    }
}
