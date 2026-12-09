using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia.Threading;
using Ciron.Core;
using Ciron.Core.Navigation;
using Ciron.Personalization;
using Ciron.Shield;
using Ciron.Shield.Fingerprint;
using Ciron.UI.ViewModels;

namespace Ciron.LeakTests;

/// <summary>
/// PV-13 (CLAUDE.md rule 9, RF-PER-04, RF-PER-06, RF-PER-07): no personalization setting changes
/// what sites can read. Every setting is changed through the real settings path (PreferencesService
/// → MainViewModel → BrowserSession) and everything the engine was told that a site could observe
/// (document-start scripts, User-Agent, Client Hints, navigation headers) must stay identical to
/// the defaults. A new setting without a case here fails <see cref="PV13_EverySettingHasACase"/>.
/// </summary>
public class PV13_PersonalizationTests
{
    private const uint Seed = 7;

    /// <summary>One change per setting of <see cref="UserPreferences"/>, by property name.</summary>
    public static readonly IReadOnlyDictionary<string, Func<UserPreferences, UserPreferences>[]> Cases =
        new Dictionary<string, Func<UserPreferences, UserPreferences>[]>
        {
            [nameof(UserPreferences.Theme)] = [p => p with { Theme = ThemeChoice.Dark }, p => p with { Theme = ThemeChoice.Light }],
            [nameof(UserPreferences.Accent)] = [p => p with { Accent = AccentChoice.Blue }, p => p with { Accent = AccentChoice.Amber }],
            [nameof(UserPreferences.Toolbar)] = [p => p with { Toolbar = ToolbarPosition.Top }],
            [nameof(UserPreferences.SearchEngines)] = [p => p with { SearchEngines = p.SearchEngines.Add(new SearchEngineEntry("Otro", "https://otro.example/?q=%s")) }],
            [nameof(UserPreferences.DefaultSearchEngine)] = [p => p with { DefaultSearchEngine = "Mojeek" }],
            [nameof(UserPreferences.HomePage)] = [p => p with { HomePage = HomePageKind.Blank }],
            [nameof(UserPreferences.HomeUrl)] = [p => p with { HomePage = HomePageKind.Url, HomeUrl = "https://inicio.example/" }],
            [nameof(UserPreferences.QuickLinks)] = [p => p with { QuickLinks = [new QuickLink("Wiki", "https://es.wikipedia.org/")] }],
            [nameof(UserPreferences.TextScale)] = [p => p with { TextScale = 1.6 }, p => p with { TextScale = 0.85 }],
            [nameof(UserPreferences.HighContrast)] = [p => p with { HighContrast = true }],
            [nameof(UserPreferences.DataSaver)] = [p => p with { DataSaver = true }],
            [nameof(UserPreferences.DarkenPages)] = [p => p with { DarkenPages = true }],
            [nameof(UserPreferences.Language)] = [p => p with { Language = UiLanguage.English }, p => p with { Language = UiLanguage.Spanish }],
        };

    [Fact]
    public void PV13_EverySettingHasACase()
    {
        var settings = typeof(UserPreferences)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is not null && p.Name != "EqualityContract")
            .Select(p => p.Name)
            .Order();

        Assert.Equal(settings, Cases.Keys.Order());
    }

    [Fact]
    public void PV13_NoSettingChangesWhatSitesCanRead() => UiThread.Run(NoSettingChangesWhatSitesCanRead);

    [Fact]
    public void PV13_DarkeningAndDataSaverReachTheEngineOnlyThroughTheirOwnSwitches() => UiThread.Run(DarkeningAndDataSaver);

    private static void NoSettingChangesWhatSitesCanRead()
    {
        var culture = CultureInfo.CurrentUICulture;
        var defaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            var baseline = Observe(p => p);
            Assert.Contains("\"userAgent\"", baseline, StringComparison.Ordinal); // The snapshot is not empty.

            foreach (var (setting, changes) in Cases)
            {
                foreach (var change in changes)
                {
                    Assert.True(baseline == Observe(change), $"PV-13: the setting '{setting}' changed what sites can read.");
                }
            }

            // All at once.
            Assert.Equal(baseline, Observe(p => Cases.Values.Aggregate(p, (current, changes) => changes[0](current))));
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = defaultCulture;
        }
    }

    private static void DarkeningAndDataSaver()
    {
        // The two settings that do touch pages are still invisible to scripts: darkening is a layer
        // over the picture (RF-PER-06) and the data saver only declines downloads (RF-PER-05).
        var world = new World();
        world.Preferences.Update(p => p with { DarkenPages = true, DataSaver = true });
        Dispatcher.UIThread.RunJobs();

        Assert.True(world.Session.PageDarkening);
        Assert.True(world.Session.DataSaver);
        Assert.All(world.Factory.Created, e => Assert.True(e.PageDarkening));
    }

    private static string Observe(Func<UserPreferences, UserPreferences> change)
    {
        var world = new World();
        world.Preferences.Update(change);
        Dispatcher.UIThread.RunJobs();

        // Browse a little with the setting applied: a search, a new home tab, a direct address.
        world.Session.NavigateAsync("consulta de prueba").GetAwaiter().GetResult();
        world.Session.OpenHomeTabAsync().GetAwaiter().GetResult();
        world.Session.NavigateAsync("https://sitio.example/pagina").GetAwaiter().GetResult();

        return JsonSerializer.Serialize(world.Factory.Created.Select(e => new
        {
            scripts = e.Scripts,
            userAgent = e.UserAgent,
            hints = e.ClientHints,
            headers = e.NavigationHeaders,
        }));
    }

    private sealed class World
    {
        public World()
        {
            var network = new FakeShieldNetwork();
            var shield = new ShieldController(network);
            var fingerprint = new FingerprintShield(UniformProfile.Load("android-v1", chromeMajor: 140), Seed);
            Session = new BrowserSession(
                new ShieldedEngineFactory(Factory, shield, fingerprint),
                shield,
                new AddressBarInterpreter(SearchEngine.ProvisionalDefault));
            ViewModel = new MainViewModel(Session, surface: null, preferences: Preferences);
            network.CompleteStart();
            Assert.True(Session.StartAsync(() => HomePage.Local(StartPage.BuildBlank())).GetAwaiter().GetResult());
        }

        public FakeEngineFactory Factory { get; } = new();

        public PreferencesService Preferences { get; } = new();

        public BrowserSession Session { get; }

        public MainViewModel ViewModel { get; }
    }

    /// <summary>Avalonia's dispatcher belongs to one thread: everything that uses it runs there.</summary>
    private static class UiThread
    {
        private static readonly System.Collections.Concurrent.BlockingCollection<Action> Work = [];

        static UiThread()
        {
            new Thread(() =>
            {
                foreach (var action in Work.GetConsumingEnumerable())
                {
                    action();
                }
            })
            { IsBackground = true, Name = "PV-13 UI thread" }.Start();
        }

        public static void Run(Action test)
        {
            var done = new TaskCompletionSource();
            Work.Add(() =>
            {
                try
                {
                    test();
                    done.SetResult();
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            });
            done.Task.GetAwaiter().GetResult();
        }
    }
}
