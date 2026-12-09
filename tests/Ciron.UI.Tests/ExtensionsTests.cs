using Avalonia.Controls;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Tests.Fakes;
using Ciron.Shield;
using Ciron.UI.Composition;
using Ciron.UI.Resources;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;

namespace Ciron.UI.Tests;

/// <summary>The extensions screen over the real manager and the real encrypted store (CU-04, RF-EXT-01..04, RF-EXT-10).</summary>
public class ExtensionsTests
{
    private const string Manifest = """
        {"manifest_version":3,"name":"Notas","version":"1.2.0","ciron":{"min_version":"0.1"},
         "permissions":["storage"],"host_permissions":["https://*.example.org/*"]}
        """;

    private sealed class World : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-ext-" + Guid.NewGuid().ToString("N"));

        public World(TestSigningKey? trusted = null)
        {
            Storage = new CironStorage(Path.Combine(_directory, "ciron.db"), new InMemoryKeyProvider());
            var network = new FakeShieldNetwork();
            Session = new BrowserSession(new FakeEngineFactory(), new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            Storage.Attach(Session);
            Manager = new ExtensionManager(
                new DatabaseExtensionRepository(Storage.Database),
                trusted is null ? TrustedKeyStore.Empty : new TrustedKeyStore([trusted.Trusted]));
            Gate = new ExtensionNetworkGate(() => null);
            var services = new ExtensionServices(Manager, new ExtensionCatalog(CatalogOptions.NotConfigured, () => null), Gate);
            ViewModel = new MainViewModel(Session, surface: null, storage: Storage, extensions: services);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => null).GetAwaiter().GetResult());
            Window = new Window { Content = new MainView { DataContext = ViewModel }, Width = 400, Height = 800 };
            Window.Show();
            HeadlessUi.Pump();
        }

        public CironStorage Storage { get; }

        public BrowserSession Session { get; }

        public ExtensionManager Manager { get; }

        public ExtensionNetworkGate Gate { get; }

        public MainViewModel ViewModel { get; }

        public Window Window { get; }

        public void Dispose()
        {
            HeadlessUi.Pump(); // Refreshes posted by the manager must not outlive the store.
            Window.Close();
            Storage.Dispose();
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void A_signed_package_shows_its_permissions_first_and_installs_only_on_confirm() => HeadlessUi.Run(() =>
    {
        var key = new TestSigningKey();
        using var world = new World(key);
        var vm = world.ViewModel.Extensions!;
        world.ViewModel.ToggleExtensionsCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(world.ViewModel.IsExtensionsOpen);
        Assert.False(world.ViewModel.IsPageVisible);
        Assert.True(vm.IsEmpty);

        vm.Review(new CxtBuilder(Manifest).BuildSigned(key));
        HeadlessUi.Pump();

        Assert.True(vm.IsReviewing);
        Assert.True(vm.CanConfirm);
        Assert.NotEmpty(vm.ReviewPermissions);
        Assert.Contains("Notas", vm.ReviewTitle, StringComparison.Ordinal);
        Assert.Empty(world.Manager.Installed); // RF-EXT-03: nothing before the user accepts.

        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();

        var item = Assert.Single(vm.Items);
        Assert.Equal("Notas", item.Name);
        Assert.True(item.Enabled);
        Assert.False(vm.IsReviewing);
        Assert.True(item.HasSiteAccess);

        // RF-EXT-04: switches act on the manager and survive a restart (encrypted store).
        item.Enabled = false;
        item.AccessIndex = (int)SiteAccessMode.OnClick;
        var reloaded = Assert.Single(new ExtensionManager(new DatabaseExtensionRepository(world.Storage.Database), new TrustedKeyStore([key.Trusted])).Installed);
        Assert.False(reloaded.Enabled);
        Assert.Equal(SiteAccessMode.OnClick, reloaded.SiteAccess);

        HeadlessUi.Pump();
        Assert.Single(vm.Items).UninstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsEmpty);
        Assert.Empty(world.Manager.Installed);
    });

    [Fact]
    public void An_unsigned_or_tampered_package_cannot_be_confirmed() => HeadlessUi.Run(() =>
    {
        var key = new TestSigningKey();
        using var world = new World(key);
        var vm = world.ViewModel.Extensions!;

        vm.Review(new CxtBuilder(Manifest).BuildUnsigned());
        Assert.True(vm.IsReviewing);
        Assert.False(vm.CanConfirm);
        Assert.NotEqual(string.Empty, vm.ReviewProblem);

        var signed = new CxtBuilder(Manifest).File("a.js", "1").BuildSigned(key);
        vm.Review(CxtBuilder.Tamper(signed, "a.js", "2")); // PV-16
        Assert.False(vm.CanConfirm);
        Assert.NotEqual(string.Empty, vm.ReviewProblem);

        vm.ConfirmInstallCommand.Execute(null);
        Assert.Empty(world.Manager.Installed);

        vm.CancelReviewCommand.Execute(null);
        Assert.False(vm.IsReviewing);
    });

    [Fact]
    public void Developer_mode_shows_a_permanent_warning_and_allows_unsigned_packages() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;
        Assert.False(vm.DeveloperMode); // RF-EXT-10: off by default.
        Assert.False(world.ViewModel.HasDeveloperWarning);
        Assert.DoesNotContain(Strings.Ext_DevWarning, world.ViewModel.ShieldText, StringComparison.Ordinal);

        vm.DeveloperMode = true;
        HeadlessUi.Pump();

        Assert.True(world.Manager.DeveloperMode);
        Assert.True(world.ViewModel.HasDeveloperWarning);
        Assert.Contains(Strings.Ext_DevWarning, world.ViewModel.ShieldText, StringComparison.Ordinal);
        Assert.Contains(Strings.Ext_DevWarning, world.ViewModel.ShieldIndicatorName, StringComparison.Ordinal);

        vm.Review(new CxtBuilder(Manifest).BuildUnsigned());
        Assert.True(vm.CanConfirm);
        Assert.Equal(Strings.Ext_Developer, vm.ReviewNote);
        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(Assert.Single(vm.Items).HasOrigin);

        vm.DeveloperMode = false;
        HeadlessUi.Pump();
        Assert.False(world.ViewModel.HasDeveloperWarning);
        Assert.False(Assert.Single(world.Manager.Installed).Enabled);
        Assert.False(Assert.Single(vm.Items).Enabled);
    });

    [Fact]
    public void Erase_everything_removes_extensions_and_developer_mode() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;
        vm.DeveloperMode = true;
        vm.Review(new CxtBuilder(Manifest).BuildUnsigned());
        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Single(world.Manager.Installed);

        world.Session.EraseEverythingAsync().GetAwaiter().GetResult(); // RF-FAV-03
        HeadlessUi.Pump();

        Assert.Empty(world.Manager.Installed);
        Assert.False(world.Manager.DeveloperMode);
        Assert.True(vm.IsEmpty);
        Assert.False(world.ViewModel.HasDeveloperWarning);
        Assert.Empty(new DatabaseExtensionRepository(world.Storage.Database).LoadAll());
    });

    [Fact]
    public void The_catalog_says_so_when_it_is_not_available_and_blocked_connections_are_listed() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;

        vm.OpenCatalogCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(Strings.Ext_CatalogNone, vm.Message);
        Assert.False(vm.HasCatalogItems);

        vm.DeveloperMode = true;
        vm.Review(new CxtBuilder(Manifest).BuildUnsigned());
        vm.ConfirmInstallCommand.Execute(null);
        var extension = Assert.Single(world.Manager.Installed);
        Assert.False(world.Gate.Check(extension, new Uri("https://otro.example.com/x")).Allowed); // RF-EXT-08
        vm.Refresh();
        Assert.True(vm.HasBlocked);
        Assert.Contains("otro.example.com", Assert.Single(vm.BlockedItems), StringComparison.Ordinal);
    });
}
