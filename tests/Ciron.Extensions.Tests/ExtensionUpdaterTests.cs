using Ciron.Extensions.Management;
using Ciron.Extensions.Packaging;
using Ciron.Tests.Fakes;

namespace Ciron.Extensions.Tests;

/// <summary>Automatic extension updates through the tunnel; a new permission is held until accepted (RF-EXT-12).</summary>
public class ExtensionUpdaterTests
{
    private readonly TestSigningKey _key = new();
    private readonly InMemoryExtensionRepository _repository = new();

    private ExtensionManager Manager() => new(_repository, new TrustedKeyStore([_key.Trusted]));

    private byte[] Package(string version, string permissions)
        => new CxtBuilder($$"""
            { "manifest_version": 3, "name": "Lectura", "version": "{{version}}", "ciron": { "min_version": "0.1" },
              "permissions": [{{permissions}}], "background": { "service_worker": "b.js" } }
            """).File("b.js", "// fondo").BuildSigned(_key);

    private static ExtensionUpdater Updater(ExtensionManager manager, byte[]? offered)
        => new(manager, (_, _) => Task.FromResult(offered));

    [Fact]
    public async Task A_newer_version_with_the_same_permissions_is_applied_without_asking()
    {
        var manager = Manager();
        var installed = manager.Install(Package("1.0.0", "\"storage\""))!;
        var updater = Updater(manager, Package("1.1.0", "\"storage\""));

        var outcome = await updater.CheckAsync(installed, TestContext.Current.CancellationToken);

        Assert.Equal(ExtensionUpdateOutcome.Applied, outcome);
        Assert.Equal(new Version(1, 1, 0), manager.Find(installed.Id)!.Manifest.Version);
        Assert.Empty(updater.Pending);
    }

    [Fact]
    public async Task A_new_permission_holds_the_update_until_the_user_accepts()
    {
        var manager = Manager();
        var installed = manager.Install(Package("1.0.0", "\"storage\""))!;
        var updater = Updater(manager, Package("2.0.0", "\"storage\", \"network\""));

        var outcome = await updater.CheckAsync(installed, TestContext.Current.CancellationToken);

        Assert.Equal(ExtensionUpdateOutcome.Pending, outcome);
        Assert.Equal(new Version(1, 0, 0), manager.Find(installed.Id)!.Manifest.Version); // Still the old one.
        var pending = Assert.Single(updater.Pending);
        Assert.Equal(new Version(2, 0, 0), pending.ToVersion);

        Assert.True(updater.AcceptPending(installed.Id));
        Assert.Equal(new Version(2, 0, 0), manager.Find(installed.Id)!.Manifest.Version);
        Assert.Empty(updater.Pending);
    }

    [Fact]
    public async Task A_dismissed_update_is_not_applied()
    {
        var manager = Manager();
        var installed = manager.Install(Package("1.0.0", "\"storage\""))!;
        var updater = Updater(manager, Package("2.0.0", "\"storage\", \"network\""));
        await updater.CheckAsync(installed, TestContext.Current.CancellationToken);

        updater.Dismiss(installed.Id);
        Assert.Empty(updater.Pending);
        Assert.False(updater.AcceptPending(installed.Id));
        Assert.Equal(new Version(1, 0, 0), manager.Find(installed.Id)!.Manifest.Version);
    }

    [Fact]
    public async Task The_same_or_an_older_version_is_ignored()
    {
        var manager = Manager();
        var installed = manager.Install(Package("1.2.0", "\"storage\""))!;
        var updater = Updater(manager, Package("1.2.0", "\"storage\""));
        Assert.Equal(ExtensionUpdateOutcome.None, await updater.CheckAsync(installed, TestContext.Current.CancellationToken));

        var older = Updater(manager, Package("1.1.0", "\"storage\""));
        Assert.Equal(ExtensionUpdateOutcome.None, await older.CheckAsync(installed, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_unsigned_update_is_never_applied()
    {
        var manager = Manager();
        var installed = manager.Install(Package("1.0.0", "\"storage\""))!;
        var unsigned = new CxtBuilder("""
            { "manifest_version": 3, "name": "Lectura", "version": "2.0.0", "ciron": { "min_version": "0.1" },
              "permissions": ["storage"], "background": { "service_worker": "b.js" } }
            """).File("b.js", "// fondo").BuildUnsigned();
        var updater = Updater(manager, unsigned);

        Assert.Equal(ExtensionUpdateOutcome.None, await updater.CheckAsync(installed, TestContext.Current.CancellationToken));
        Assert.Equal(new Version(1, 0, 0), manager.Find(installed.Id)!.Manifest.Version);
    }
}
