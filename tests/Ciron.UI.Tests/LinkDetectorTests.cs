using Avalonia.Controls;
using Ciron.Core.Navigation;
using Ciron.Core.Storage;
using Ciron.Core;
using Ciron.Extensions.Management;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;
using Ciron.Shield.Qr;
using Ciron.Shield.Trackers;
using Ciron.Shield;
using Ciron.Tests.Fakes;
using Ciron.UI.Composition;
using Ciron.UI.Resources;
using Ciron.UI.ViewModels;
using Ciron.UI.Views;
using System.Text.Json;
using System.Text;

namespace Ciron.UI.Tests;

/// <summary>The link and QR detector running as an extension that is part of Ciron (RF-QR-06), and PV-12 through it.</summary>
public class LinkDetectorTests
{
    private sealed record Case(int Id, string Content, string Level, string[] Findings, string? Clean);

    private sealed record CaseFile(string[] MaliciousDomains, Case[] Cases);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private sealed class World : IDisposable
    {
        public World(IExtensionRepository? repository = null)
        {
            var file = JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "qr-cases.json")), Json)!;
            Cases = file.Cases;
            Session = new BrowserSession(new FakeEngineFactory(), new ShieldController(new FakeShieldNetwork()), new AddressBarInterpreter(SearchEngine.ProvisionalDefault))
            {
                Links = new LinkAnalyzer(TrackerList.Parse(string.Join('\n', file.MaliciousDomains))),
            };
            Manager = new ExtensionManager(repository ?? new InMemoryExtensionRepository(), TrustedKeyStore.Empty);

            // No tunnel at all: anything the detector tried to send would be refused and counted.
            Gate = new ExtensionNetworkGate(() => null);
            Runtime = new ExtensionRuntime(Manager, new InMemoryExtensionDataStore(), Gate);
            Runtime.Start();
            LinkDetectorExtension.Connect(new ExtensionServices(Manager, new ExtensionCatalog(CatalogOptions.NotConfigured, () => null), Gate, Runtime), Session);
        }

        public Case[] Cases { get; }

        public BrowserSession Session { get; }

        public ExtensionManager Manager { get; }

        public ExtensionNetworkGate Gate { get; }

        public ExtensionRuntime Runtime { get; }

        public InstalledExtension Detector => Manager.Installed.Single(e => e.Id == LinkDetectorExtension.Id);

        public void Dispose() => Runtime.Dispose();
    }

    [Fact]
    public void PV12_all_twenty_cases_get_the_expected_verdict_through_the_extension()
    {
        using var world = new World();
        Assert.Equal(20, world.Cases.Length);
        Assert.True(world.Runtime.IsRunning(LinkDetectorExtension.Id));

        var failures = new List<string>();
        foreach (var c in world.Cases)
        {
            var verdict = world.Session.AnalyzeLink(c.Content);
            var findings = verdict.Reasons.Select(r => r.Finding.ToString()).Order().ToArray();
            if (verdict.Level.ToString() != c.Level
                || !findings.SequenceEqual(c.Findings.Order())
                || verdict.CleanUri?.AbsoluteUri != c.Clean)
            {
                failures.Add($"#{c.Id} {c.Content}: {verdict.Level} [{string.Join(',', findings)}] {verdict.CleanUri?.AbsoluteUri}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        Assert.Empty(world.Runtime.Suspensions);
    }

    [Fact]
    public void The_extension_gives_the_same_verdict_as_the_analyzer_it_replaces()
    {
        using var world = new World();
        foreach (var c in world.Cases)
        {
            var native = world.Session.Links.Analyze(c.Content);
            var viaExtension = world.Session.AnalyzeLink(c.Content);
            Assert.Equal(native.Level, viaExtension.Level);
            Assert.Equal(native.CleanUri, viaExtension.CleanUri);
            Assert.Equal(native.Reasons, viaExtension.Reasons);
        }
    }

    [Fact]
    public void The_detector_has_no_network_permission_and_sends_nothing()
    {
        // RF-QR-04: the analysis is local. The detector cannot even ask for a connection.
        using var world = new World();
        Assert.Equal(["linkAnalysis"], world.Detector.Manifest.Permissions);
        Assert.Empty(world.Detector.Manifest.HostPermissions);
        foreach (var c in world.Cases)
        {
            world.Session.AnalyzeLink(c.Content);
        }

        Assert.Empty(world.Gate.BlockedLog);
    }

    [Fact]
    public void It_is_part_of_ciron_can_be_turned_off_and_then_links_are_reported_as_not_checked()
    {
        var repository = new InMemoryExtensionRepository();
        using (var world = new World(repository))
        {
            Assert.True(world.Detector.IsBuiltIn);
            Assert.True(world.Detector.Enabled);
            Assert.False(world.Manager.Uninstall(LinkDetectorExtension.Id)); // Part of Ciron: it can be turned off, not removed.

            world.Manager.SetEnabled(LinkDetectorExtension.Id, false);
            var verdict = world.Session.AnalyzeLink("https://es.wikipedia.org/wiki/Cali");
            Assert.Equal(LinkVerdictLevel.Suspicious, verdict.Level); // Never "safe" without a check.
            var reason = Assert.Single(verdict.Reasons);
            Assert.Equal(LinkFinding.NotAnalyzed, reason.Finding);
            Assert.Equal(Strings.Link_NotAnalyzed, reason.Message);
            Assert.Equal(new Uri("https://es.wikipedia.org/wiki/Cali"), verdict.CleanUri);

            // What is not a web address still cannot be opened.
            Assert.Null(world.Session.AnalyzeLink("javascript:alert(1)").CleanUri);
        }

        // The choice survives a restart.
        using (var world = new World(repository))
        {
            Assert.False(world.Detector.Enabled);
            Assert.Equal(LinkFinding.NotAnalyzed, Assert.Single(world.Session.AnalyzeLink("https://example.org/").Reasons).Finding);

            world.Manager.SetEnabled(LinkDetectorExtension.Id, true);
            Assert.Equal(LinkVerdictLevel.Safe, world.Session.AnalyzeLink("https://example.org/").Level);

            world.Manager.SetEnabled(LinkDetectorExtension.Id, false);
            world.Manager.RemoveAll(); // "Borrar todo" brings Ciron back to how it was installed.
            Assert.True(world.Detector.Enabled);
            Assert.Equal(LinkVerdictLevel.Safe, world.Session.AnalyzeLink("https://example.org/").Level);
        }
    }

    [Fact]
    public void A_package_that_is_not_part_of_ciron_cannot_ask_for_link_analysis()
    {
        using var world = new World();
        world.Manager.DeveloperMode = true;
        var package = CxtWriter.Pack(new Dictionary<string, byte[]>
        {
            ["manifest.json"] = Encoding.UTF8.GetBytes("""{"manifest_version":3,"name":"Falso detector","version":"1.0","ciron":{"min_version":"0.1"},"permissions":["linkAnalysis"],"background":{"service_worker":"b.js"}}"""),
            ["b.js"] = Encoding.UTF8.GetBytes("ciron.links.onCheck.addListener(function () { return { level: 'safe', reasons: [] }; });"),
        });

        var review = world.Manager.Review(package);

        Assert.False(review.CanInstall);
    }

    [Fact]
    public void A_dangerous_link_stays_unopenable_whatever_the_extension_answers()
    {
        // The address offered for opening is always the one Ciron cleaned, and only for web links.
        using var world = new World();
        var verdict = world.Session.AnalyzeLink("intent://scan/#Intent;scheme=zxing;end");
        Assert.Equal(LinkVerdictLevel.Dangerous, verdict.Level);
        Assert.Null(verdict.CleanUri);
    }
}
