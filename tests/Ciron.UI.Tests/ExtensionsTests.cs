using Avalonia.Controls;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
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

        public World(TestSigningKey? trusted = null, Func<InstalledExtension, CancellationToken, Task<byte[]?>>? updateSource = null)
        {
            Storage = new CironStorage(Path.Combine(_directory, "ciron.db"), new InMemoryKeyProvider());
            var network = new FakeShieldNetwork();
            Session = new BrowserSession(Factory, new ShieldController(network), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            Storage.Attach(Session);
            Manager = new ExtensionManager(
                new DatabaseExtensionRepository(Storage.Database),
                trusted is null ? TrustedKeyStore.Empty : new TrustedKeyStore([trusted.Trusted]));
            Gate = new ExtensionNetworkGate(() => null);
            Runtime = new ExtensionRuntime(Manager, new DatabaseExtensionDataStore(Storage.Database), Gate, new BackgroundLimits { EventTime = TimeSpan.FromMilliseconds(300) });
            Updater = updateSource is null ? null : new ExtensionUpdater(Manager, updateSource);
            var services = new ExtensionServices(Manager, new ExtensionCatalog(CatalogOptions.NotConfigured, () => null), Gate, Runtime, Updater);
            ViewModel = new MainViewModel(Session, surface: null, storage: Storage, extensions: services);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.At(new Uri("https://www.example.org/articulo"))).GetAwaiter().GetResult());
            Window = new Window { Content = new MainView { DataContext = ViewModel }, Width = 400, Height = 800 };
            Window.Show();
            HeadlessUi.Pump();
        }

        public CironStorage Storage { get; }

        public FakeEngineFactory Factory { get; } = new();

        public ExtensionRuntime Runtime { get; }

        public BrowserSession Session { get; }

        public ExtensionManager Manager { get; }

        public ExtensionUpdater? Updater { get; }

        public ExtensionNetworkGate Gate { get; }

        public MainViewModel ViewModel { get; }

        public Window Window { get; }

        public void Dispose()
        {
            HeadlessUi.Pump(); // Refreshes posted by the manager must not outlive the store.
            Runtime.Dispose();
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
        Assert.DoesNotContain(world.Manager.Installed, e => !e.IsBuiltIn); // RF-EXT-03: nothing before the user accepts.

        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();

        var item = Assert.Single(Installed(vm));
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
        Assert.Single(Installed(vm)).UninstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.True(vm.IsEmpty);
        Assert.DoesNotContain(world.Manager.Installed, e => !e.IsBuiltIn);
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
        Assert.DoesNotContain(world.Manager.Installed, e => !e.IsBuiltIn);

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
        Assert.True(Assert.Single(Installed(vm)).HasOrigin);

        vm.DeveloperMode = false;
        HeadlessUi.Pump();
        Assert.False(world.ViewModel.HasDeveloperWarning);
        Assert.False(Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Enabled);
        Assert.False(Assert.Single(Installed(vm)).Enabled);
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
        Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn);

        world.Session.EraseEverythingAsync().GetAwaiter().GetResult(); // RF-FAV-03
        HeadlessUi.Pump();

        Assert.DoesNotContain(world.Manager.Installed, e => !e.IsBuiltIn);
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
        var extension = Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn);
        Assert.False(world.Gate.Check(extension, new Uri("https://otro.example.com/x")).Allowed); // RF-EXT-08
        vm.Refresh();
        Assert.True(vm.HasBlocked);
        Assert.Contains("otro.example.com", Assert.Single(vm.BlockedItems), StringComparison.Ordinal);
    });
    [Fact]
    public void Samples_are_offered_only_in_developer_mode_and_install_through_the_same_review() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;
        Assert.False(vm.HasSamples);

        vm.DeveloperMode = true;
        HeadlessUi.Pump();
        Assert.Equal(5, vm.SampleItems.Count); // RF-EXT-07: the five level 1 samples.

        vm.SampleItems.Single(s => s.Name == "Notas").InstallCommand.Execute(null);
        Assert.True(vm.IsReviewing);
        Assert.True(vm.CanConfirm);
        Assert.NotEmpty(vm.ReviewPermissions);
        Assert.DoesNotContain(world.Manager.Installed, e => !e.IsBuiltIn); // Nothing before the user accepts.

        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal("Notas", Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Manifest.Name);
        Assert.Equal(4, vm.SampleItems.Count);
        Assert.DoesNotContain(vm.SampleItems, s => s.Name == "Notas");
    });

    [Fact]
    public void The_menu_offers_what_extensions_add_and_a_popup_opens_in_its_own_tab() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;
        vm.DeveloperMode = true;
        vm.SampleItems.Single(s => s.Name == "Notas").InstallCommand.Execute(null);
        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();
        var page = world.Factory.Created[0];
        Assert.Equal(2, page.ExtensionScripts.Count); // Runtime and clean-up: Notas has no content scripts.
        page.ScriptResult = "\"frase elegida\"";

        world.ViewModel.ToggleMenuCommand.Execute(null);
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return world.ViewModel.ExtensionActions.Count == 3; }, TimeSpan.FromSeconds(5));
        var texts = world.ViewModel.ExtensionActions.Select(a => a.Text).ToList();
        Assert.Equal(3, texts.Count); // The popup and the two menu entries of Notas.
        Assert.Contains(texts, t => t == string.Format(Strings.Ext_OpenPopup, "Notas"));

        // A menu entry reaches the extension, which stores the note (encrypted database).
        world.ViewModel.ExtensionActions.Single(a => a.Text.Contains("selección", StringComparison.Ordinal)).RunCommand.Execute(null);
        var notas = Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn);
        var data = new DatabaseExtensionDataStore(world.Storage.Database);
        SpinWait.SpinUntil(() => data.Load(notas.Id).ContainsKey("notas"), TimeSpan.FromSeconds(5));
        Assert.Contains("frase elegida", data.Load(notas.Id)["notas"], StringComparison.Ordinal);
        Assert.False(world.ViewModel.IsMenuOpen);

        world.ViewModel.ToggleMenuCommand.Execute(null);
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return world.ViewModel.ExtensionActions.Count == 3; }, TimeSpan.FromSeconds(5));
        world.ViewModel.ExtensionActions.First(a => a.Text == string.Format(Strings.Ext_OpenPopup, "Notas")).RunCommand.Execute(null);
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return world.Factory.Created.Count == 2 && world.Factory.Created[1].LocalPage is not null; }, TimeSpan.FromSeconds(5));

        var popup = world.Factory.Created[1];
        Assert.Contains("<h1>Notas</h1>", popup.LocalPage, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy", popup.LocalPage, StringComparison.Ordinal);
        Assert.Empty(popup.Navigations);
        Assert.Equal(3, popup.ExtensionScripts.Count); // Runtime, the popup's API, clean-up.
        Assert.True(popup.FireRequest("https://www.example.org/x.js", isMainFrame: false)); // A popup loads nothing from the network.
        Assert.False(page.FireRequest("https://www.example.org/x.js", isMainFrame: false));
    });

    [Fact]
    public void A_suspended_extension_is_reported_and_listed() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel.Extensions!;
        vm.DeveloperMode = true;
        const string Looping = """
            {"manifest_version":3,"name":"Bucle","version":"1.0.0","ciron":{"min_version":"0.1"},"permissions":[],"background":{"service_worker":"bg.js"}}
            """;
        vm.Review(new CxtBuilder(Looping).File("bg.js", "for (;;) { }").BuildUnsigned());
        vm.ConfirmInstallCommand.Execute(null);

        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return vm.SuspendedItems.Count == 1; }, TimeSpan.FromSeconds(10));

        Assert.Equal(string.Format(Strings.Ext_Suspended_Time, "Bucle"), Assert.Single(vm.SuspendedItems)); // RF-EXT-06
        Assert.Equal(string.Format(Strings.Ext_Suspended_Time, "Bucle"), world.ViewModel.PageText);
        Assert.False(Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Enabled);
        Assert.False(Assert.Single(Installed(vm)).Enabled);
    });

    [Fact]
    public void An_update_that_adds_permissions_waits_for_the_user_then_applies(/* RF-EXT-12 */) => HeadlessUi.Run(() =>
    {
        var key = new TestSigningKey();
        // The newer version of "Notas" asks for a permission it did not have before.
        const string Newer = """
            {"manifest_version":3,"name":"Notas","version":"1.3.0","ciron":{"min_version":"0.1"},
             "permissions":["storage","contextMenus"],"host_permissions":["https://*.example.org/*"]}
            """;
        var newerPackage = new CxtBuilder(Newer).BuildSigned(key);
        using var world = new World(key, (_, _) => Task.FromResult<byte[]?>(newerPackage));
        var vm = world.ViewModel.Extensions!;

        // Install the current version the normal way.
        vm.Review(new CxtBuilder(Manifest).BuildSigned(key));
        vm.ConfirmInstallCommand.Execute(null);
        HeadlessUi.Pump();
        Assert.Equal(new Version(1, 2, 0), Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Manifest.Version);

        // A check finds the newer version; because it asks for a new permission, it is held.
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return vm.CheckUpdatesCommand.CanExecute(null); }, TimeSpan.FromSeconds(5));
        vm.CheckUpdatesCommand.Execute(null);
        SpinWait.SpinUntil(() => { HeadlessUi.Pump(); return vm.HasPendingUpdates; }, TimeSpan.FromSeconds(10));

        var pending = Assert.Single(vm.PendingUpdates);
        Assert.True(pending.HasNewPermissions);
        Assert.Contains("Notas", pending.Headline, StringComparison.Ordinal);
        // Still the old version until the user accepts (RF-EXT-12: new permissions need consent).
        Assert.Equal(new Version(1, 2, 0), Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Manifest.Version);

        pending.AcceptCommand.Execute(null);
        HeadlessUi.Pump();

        Assert.False(vm.HasPendingUpdates);
        Assert.Equal(new Version(1, 3, 0), Assert.Single(world.Manager.Installed, e => !e.IsBuiltIn).Manifest.Version);
    });

    private static IEnumerable<ExtensionItemViewModel> Installed(ExtensionsViewModel vm) => vm.Items.Where(i => i.CanUninstall);
}
