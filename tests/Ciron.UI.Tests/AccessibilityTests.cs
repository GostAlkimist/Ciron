using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Personalization;
using Ciron.Shield;
using Ciron.UI.Appearance;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;

namespace Ciron.UI.Tests;

/// <summary>
/// Usability for any person, whatever their level (RNF-USA-01..03, skill ciron-ui-personalizacion,
/// WCAG 2.1 AA). Every control a person can tap, on every screen, must:
///  - have a touch target of at least 48 dp, and
///  - carry a name a screen reader can read (from its text or AutomationProperties.Name).
/// The Shield state must also be told in words, never by colour alone (RI-UI-03).
/// This runs the real screen, so a control that is too small or unnamed fails here, not on a phone.
/// </summary>
public class AccessibilityTests
{
    private sealed class World : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "ciron-a11y-" + Guid.NewGuid().ToString("N"));

        public World()
        {
            Storage = new CironStorage(Path.Combine(_directory, "ciron.db"), new InMemoryKeyProvider());
            Preferences = new PreferencesService(new KeyValuePreferencesStore(Storage.Settings));
            ShieldNetwork = new FakeShieldNetwork();
            Session = new BrowserSession(Factory, new ShieldController(ShieldNetwork), new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            Storage.Attach(Session);
            ViewModel = new MainViewModel(Session, surface: null, preferences: Preferences, storage: Storage);
            ShieldNetwork.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.At(new Uri("https://diario.example/"))).GetAwaiter().GetResult());
            View = new MainView { DataContext = ViewModel };
            Window = new Window { Content = View, Width = 400, Height = 800 };
            Window.Show();
            HeadlessUi.Pump();
        }

        public FakeEngineFactory Factory { get; } = new();

        public FakeShieldNetwork ShieldNetwork { get; }

        public CironStorage Storage { get; }

        public PreferencesService Preferences { get; }

        public BrowserSession Session { get; }

        public MainViewModel ViewModel { get; }

        public MainView View { get; }

        public Window Window { get; }

        public void Dispose()
        {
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

    private const double MinimumTouch = 48;

    private static bool IsInteractive(Control c) =>
        c is Button or CheckBox or RadioButton or ToggleButton or ComboBox or TextBox or Slider;

    private static string? AccessibleName(Control c)
    {
        var name = AutomationProperties.GetName(c);
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (c is ContentControl { Content: string text } && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return null;
    }

    private void CheckVisibleControls(World world, string screen)
    {
        HeadlessUi.Pump();
        world.Window.Measure(world.Window.ClientSize);
        world.Window.Arrange(new Avalonia.Rect(world.Window.ClientSize));
        HeadlessUi.Pump();

        // Only controls authored in XAML (TemplatedParent == null); parts generated inside another
        // control's template (a Slider's track buttons, a ComboBox's toggle) are not tapped directly.
        var controls = world.View.GetVisualDescendants()
            .OfType<Control>()
            .Where(c => IsInteractive(c) && c.TemplatedParent is null && c.IsEffectivelyVisible && c.IsEnabled)
            .ToList();

        Assert.NotEmpty(controls);

        foreach (var c in controls)
        {
            var name = AccessibleName(c);
            Assert.True(name is not null, $"[{screen}] a {c.GetType().Name} has no accessible name (text or AutomationProperties.Name).");

            var height = Math.Max(c.Bounds.Height, c.MinHeight);
            Assert.True(height >= MinimumTouch,
                $"[{screen}] '{name}' ({c.GetType().Name}) touch target is {height:0} dp, below {MinimumTouch} dp.");
        }
    }

    [Fact]
    public void Every_screen_has_named_48dp_touch_targets() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        // The toolbar is always on screen.
        CheckVisibleControls(world, "barra");

        void OpenAndCheck(string screen, Action open, Func<bool> isOpen, bool available = true)
        {
            if (!available)
            {
                return;
            }

            open();
            HeadlessUi.Pump();
            Assert.True(isOpen(), $"no abrió la pantalla {screen}");
            CheckVisibleControls(world, screen);
        }

        OpenAndCheck("menú", () => vm.ToggleMenuCommand.Execute(null), () => vm.IsMenuOpen);
        OpenAndCheck("ajustes", () => vm.ToggleSettingsCommand.Execute(null), () => vm.IsSettingsOpen, vm.HasSettings);
        OpenAndCheck("escudo", () => vm.ToggleShieldPanelCommand.Execute(null), () => vm.IsShieldPanelOpen);
        OpenAndCheck("red", () => vm.ToggleNetworkCommand.Execute(null), () => vm.IsNetworkOpen, vm.HasNetworkSettings);
        OpenAndCheck("pestañas", () => vm.ToggleTabListCommand.Execute(null), () => vm.IsTabListOpen);
        OpenAndCheck("favoritas", () => vm.ToggleFavoritesCommand.Execute(null), () => vm.IsFavoritesOpen, vm.HasLibrary);
        OpenAndCheck("historial", () => vm.ToggleHistoryCommand.Execute(null), () => vm.IsHistoryOpen, vm.HasLibrary);
        OpenAndCheck("extensiones", () => vm.ToggleExtensionsCommand.Execute(null), () => vm.IsExtensionsOpen, vm.HasExtensions);
    });

    [Fact]
    public void Shield_state_is_always_told_in_words() => HeadlessUi.Run(() =>
    {
        using var world = new World();
        var vm = world.ViewModel;

        // Active after start: the badge text says so, and the indicator has a spoken name.
        Assert.False(string.IsNullOrWhiteSpace(vm.ShieldText));
        Assert.False(string.IsNullOrWhiteSpace(vm.ShieldGlyph));
        Assert.False(string.IsNullOrWhiteSpace(vm.ShieldIndicatorName));
        Assert.True(vm.ShieldIsActive);

        // Blocked: still carries a glyph and a reason in words, not only a red tint.
        world.ShieldNetwork.FailLater("prueba");
        HeadlessUi.Pump();
        Assert.True(vm.ShieldIsBlocked);
        Assert.False(string.IsNullOrWhiteSpace(vm.ShieldText));
        Assert.False(string.IsNullOrWhiteSpace(vm.ShieldGlyph));
    });
}
