using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Ciron.Extensions.Management;
using Ciron.Extensions.Manifest;
using Ciron.Extensions.Network;
using Ciron.Extensions.Packaging;
using Ciron.Extensions.Runtime;

namespace Ciron.LeakTests;

/// <summary>
/// PV-14 (extension without network permission), PV-15 (extension against the Shield) and PV-16
/// (extension signature), at the loader level (RF-EXT-02, RF-EXT-08, RF-EXT-09). The runtime side
/// of PV-15 (scripts cannot read real values) is added with the runtime.
/// </summary>
public class PV14_16_ExtensionTests
{
    private readonly TestSigningKey _catalog = new();

    private static string Manifest(string extra)
        => "{ \"manifest_version\": 3, \"name\": \"Prueba\", \"version\": \"1.0.0\", \"ciron\": { \"min_version\": \"0.1\" }"
           + (extra.Length > 0 ? ", " + extra : string.Empty) + " }";

    private InstalledExtension Install(string extra)
    {
        var manager = new ExtensionManager(new InMemoryExtensionRepository(), new TrustedKeyStore([_catalog.Trusted]));
        var installed = manager.Install(new CxtBuilder(Manifest(extra)).BuildSigned(_catalog));
        Assert.NotNull(installed);
        return installed;
    }

    [Fact]
    public async Task PV14_WithoutNetworkPermissionTheRequestIsBlockedAndLogged()
    {
        var sent = 0;
        using var client = new HttpClient(new CountingHandler(() => sent++));
        var gate = new ExtensionNetworkGate(() => client);
        var extension = Install("\"permissions\": [\"storage\"], \"host_permissions\": [\"https://api.example.org/*\"]");

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.org/datos");
        var (response, decision) = await gate.SendAsync(extension, request, TestContext.Current.CancellationToken);

        Assert.Null(response);
        Assert.Equal(NetworkDenial.NoPermission, decision.Denial);
        Assert.Equal(0, sent);
        var logged = Assert.Single(gate.BlockedLog);
        Assert.Equal(extension.Id, logged.ExtensionId);
        Assert.Equal("api.example.org", logged.Host);
    }

    [Fact]
    public async Task PV14_WithPermissionOnlyDeclaredHttpsHostsAndOnlyThroughTheTunnel()
    {
        var sent = 0;
        using var client = new HttpClient(new CountingHandler(() => sent++));
        HttpClient? tunnel = null;
        var gate = new ExtensionNetworkGate(() => tunnel);
        var extension = Install("\"permissions\": [\"network\"], \"host_permissions\": [\"https://api.example.org/*\"]");

        // Other host and plain http: refused.
        Assert.Equal(NetworkDenial.HostNotAllowed, gate.Check(extension, new Uri("https://otro.example.com/")).Denial);
        Assert.Equal(NetworkDenial.NotHttps, gate.Check(extension, new Uri("http://api.example.org/")).Denial);

        // Allowed host but the tunnel is not ready: no request and no direct path (fail closed).
        using var first = new HttpRequestMessage(HttpMethod.Get, "https://api.example.org/datos");
        var (noTunnel, refused) = await gate.SendAsync(extension, first, TestContext.Current.CancellationToken);
        Assert.Null(noTunnel);
        Assert.Equal(NetworkDenial.TunnelNotReady, refused.Denial);
        Assert.Equal(0, sent);

        tunnel = client;
        using var second = new HttpRequestMessage(HttpMethod.Get, "https://api.example.org/datos");
        var (response, allowed) = await gate.SendAsync(extension, second, TestContext.Current.CancellationToken);
        Assert.True(allowed.Allowed);
        Assert.NotNull(response);
        response.Dispose();
        Assert.Equal(1, sent);
        Assert.Equal(3, gate.BlockedLog.Count);
    }

    [Fact]
    public void PV15_NoManifestCanAskForPowerOverTheShield()
    {
        foreach (var permission in ManifestParser.ForbiddenPermissions)
        {
            var result = ManifestParser.Parse(Manifest($"\"permissions\": [\"{permission}\"]"));
            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.Code == ManifestErrorCode.ForbiddenPermission);
        }

        // The ones that would let an extension turn the Shield off or see the real device.
        foreach (var permission in new[] { "proxy", "privacy", "webRequest", "webRequestBlocking", "nativeMessaging", "debugger", "cookies", "geolocation", "dns" })
        {
            Assert.Contains(permission, ManifestParser.ForbiddenPermissions);
            Assert.DoesNotContain(permission, ManifestParser.Level1Permissions);
        }

        // A package asking for one of them is never installable, signed or not, developer mode or not.
        var manager = new ExtensionManager(new InMemoryExtensionRepository(), new TrustedKeyStore([_catalog.Trusted])) { DeveloperMode = true };
        var package = new CxtBuilder(Manifest("\"permissions\": [\"proxy\"]"));
        Assert.False(manager.Review(package.BuildSigned(_catalog)).CanInstall);
        Assert.False(manager.Review(package.BuildUnsigned()).CanInstall);
        Assert.Null(manager.Install(package.BuildSigned(_catalog)));
    }

    [Fact]
    public void PV15_TheExtensionsLayerCannotReachTheShieldControls()
    {
        // Ciron.Extensions may use from Ciron.Shield only the signature check: nothing that starts,
        // stops or configures the Shield, the proxy or the uniform profile is even referenced.
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "Ed25519Verifier" };
        using var stream = File.OpenRead(typeof(ExtensionManager).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var fromShield = new List<string>();
        foreach (var handle in metadata.TypeReferences)
        {
            var type = metadata.GetTypeReference(handle);
            if (type.ResolutionScope.Kind == HandleKind.AssemblyReference
                && metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name) == "Ciron.Shield")
            {
                fromShield.Add(metadata.GetString(type.Name));
            }
        }

        Assert.All(fromShield, name => Assert.Contains(name, allowed));
        Assert.DoesNotContain(
            typeof(ExtensionManager).Assembly.GetReferencedAssemblies(),
            a => a.Name is "Ciron.Core" or "Ciron.Engine" or "Ciron.UI" or "Ciron.Personalization");
    }

    [Fact]
    public async Task PV15_ABackgroundScriptFindsNoRealValuesAndNoWayToTheShield()
    {
        // The script looks for anything of the device or of Ciron's internals. The page side of
        // PV-15 (content scripts) runs in tests/leak-pages/check-extensions.mjs.
        const string Probe =
            """
            ciron.runtime.onMessage.addListener(function (m, s, respond) {
              var globals = Object.getOwnPropertyNames(globalThis).filter(function (n) {
                return /shield|escudo|socks|tunnel|^host|clr|system|process|require|import|navigator|screen|window|document/i.test(n);
              });
              respond({
                globals: globals,
                api: Object.keys(ciron).sort().join(','),
                offset: new Date(2026, 6, 1).getTimezoneOffset(),
                language: typeof navigator,
                number: (1234.5).toLocaleString(),
                evaluated: (function () { try { return eval('1'); } catch (e) { return 'blocked'; } })()
              });
            });
            """;
        var manager = new ExtensionManager(new InMemoryExtensionRepository(), new TrustedKeyStore([_catalog.Trusted]));
        var installed = manager.Install(new CxtBuilder(Manifest("\"background\": { \"service_worker\": \"bg.js\" }")).File("bg.js", Probe).BuildSigned(_catalog));
        Assert.NotNull(installed);
        using var host = new BackgroundHost(installed, new ExtensionStorageArea(new InMemoryExtensionDataStore(), installed.Id), null);
        Assert.True(host.Start());

        var answer = await host.SendMessageAsync(new System.Text.Json.Nodes.JsonObject(), [], TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Empty(answer["globals"]!.AsArray());
        Assert.Equal("contextMenus,declarativeNetRequest,runtime,storage", answer["api"]!.GetValue<string>());
        Assert.Equal(0, answer["offset"]!.GetValue<int>()); // UTC, whatever the device's zone is.
        Assert.Equal("undefined", answer["language"]!.GetValue<string>());
        Assert.Equal("1,234.5", answer["number"]!.GetValue<string>()); // Neutral locale, whatever the device's language is.
        Assert.Equal("blocked", answer["evaluated"]!.ToString());
    }

    [Fact]
    public void PV16_AnAlteredPackageIsRejected()
    {
        var trusted = new TrustedKeyStore([_catalog.Trusted]);
        var signed = new CxtBuilder(Manifest(string.Empty)).File("contenido.js", "console.log('a');").BuildSigned(_catalog);
        Assert.Equal(PackageStatus.Trusted, CxtPackage.Read(signed, trusted).Status);

        var manager = new ExtensionManager(new InMemoryExtensionRepository(), trusted) { DeveloperMode = true };
        foreach (var altered in new[]
                 {
                     CxtBuilder.Tamper(signed, "contenido.js", "console.log('b');"),
                     CxtBuilder.Tamper(signed, "manifest.json", Manifest("\"permissions\": [\"network\"]")),
                     CxtBuilder.Tamper(signed, "extra.js", "1"),
                 })
        {
            Assert.Equal(PackageStatus.BadSignature, CxtPackage.Read(altered, trusted).Status);
            Assert.False(manager.Review(altered).CanInstall); // Not even in developer mode.
            Assert.Null(manager.Install(altered));
        }

        // Signed by a key Ciron does not trust: not a catalog extension.
        var other = new TestSigningKey("otra-clave");
        var foreign = new CxtBuilder(Manifest(string.Empty)).BuildSigned(other);
        Assert.Equal(PackageStatus.UntrustedKey, CxtPackage.Read(foreign, trusted).Status);
        Assert.Empty(manager.Installed);
    }

    private sealed class CountingHandler(Action onSend) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onSend();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }
}
