using System.Globalization;
using Ciron.Extensions.Manifest;
using Ciron.Extensions.Permissions;

namespace Ciron.Extensions.Tests;

/// <summary>manifest.json validation (RF-EXT-03, RF-EXT-09; skill ciron-extensiones).</summary>
public class ManifestTests
{
    private const string Full = """
        {
          "manifest_version": 3,
          "name": "Notas",
          "version": "1.2.3",
          "description": "Notas por sitio",
          "ciron": { "min_version": "0.1" },
          "permissions": ["storage", "contextMenus", "declarativeNetRequest", "network"],
          "host_permissions": ["https://*.example.org/*", "https://api.notas.example/*"],
          "content_scripts": [
            { "matches": ["https://www.example.org/*"], "js": ["content.js"], "css": ["estilo.css"], "run_at": "document_end" }
          ],
          "background": { "service_worker": "background.js" },
          "action": { "default_popup": "popup.html", "default_title": "Notas" },
          "declarative_net_request": { "rule_resources": [ { "id": "reglas", "path": "reglas.json", "enabled": true } ] }
        }
        """;

    private static ManifestErrorCode[] Codes(string json) => [.. ManifestParser.Parse(json).Errors.Select(e => e.Code)];

    private static string With(string extra)
        => "{ \"manifest_version\": 3, \"name\": \"X\", \"version\": \"1.0\", \"ciron\": { \"min_version\": \"0.1\" }" + (extra.Length > 0 ? ", " + extra : string.Empty) + " }";

    [Fact]
    public void Valid_manifest_is_read_completely()
    {
        var result = ManifestParser.Parse(Full);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.Message)));
        var m = result.Manifest!;
        Assert.Equal("Notas", m.Name);
        Assert.Equal(new Version(1, 2, 3), m.Version);
        Assert.Equal(["storage", "contextMenus", "declarativeNetRequest", "network"], m.Permissions);
        Assert.Equal(2, m.HostPermissions.Count);
        var script = Assert.Single(m.ContentScripts);
        Assert.Equal(RunAt.DocumentEnd, script.RunAt);
        Assert.Equal("background.js", m.BackgroundScript);
        Assert.Equal("popup.html", m.PopupPage);
        Assert.Equal("reglas.json", Assert.Single(m.RuleResources).Path);
        Assert.Equal(["content.js", "estilo.css", "background.js", "popup.html", "reglas.json"], m.ReferencedFiles());
    }

    [Theory]
    [InlineData("not json", ManifestErrorCode.InvalidJson)]
    [InlineData("[]", ManifestErrorCode.InvalidJson)]
    [InlineData("{ \"manifest_version\": 2, \"name\": \"X\", \"version\": \"1.0\", \"ciron\": { \"min_version\": \"0.1\" } }", ManifestErrorCode.ManifestVersion)]
    [InlineData("{ \"manifest_version\": 3, \"version\": \"1.0\", \"ciron\": { \"min_version\": \"0.1\" } }", ManifestErrorCode.Name)]
    [InlineData("{ \"manifest_version\": 3, \"name\": \"X\", \"version\": \"uno\", \"ciron\": { \"min_version\": \"0.1\" } }", ManifestErrorCode.Version)]
    [InlineData("{ \"manifest_version\": 3, \"name\": \"X\", \"version\": \"1.0\" }", ManifestErrorCode.MinVersion)]
    [InlineData("{ \"manifest_version\": 3, \"name\": \"X\", \"version\": \"1.0\", \"ciron\": { \"min_version\": \"99.0\" } }", ManifestErrorCode.NeedsNewerCiron)]
    public void Required_fields_are_enforced(string json, ManifestErrorCode expected)
        => Assert.Contains(expected, Codes(json));

    [Theory]
    [InlineData("\"permissions\": [\"teletransporte\"]", ManifestErrorCode.UnknownPermission)]
    [InlineData("\"permissions\": [\"tabs\"]", ManifestErrorCode.Level2Permission)]
    [InlineData("\"permissions\": [\"scripting\"]", ManifestErrorCode.Level2Permission)]
    [InlineData("\"web_accessible_resources\": []", ManifestErrorCode.UnknownKey)]
    [InlineData("\"content_security_policy\": {}", ManifestErrorCode.UnknownKey)]
    [InlineData("\"externally_connectable\": {}", ManifestErrorCode.UnknownKey)]
    [InlineData("\"host_permissions\": [\"<all_urls>\"]", ManifestErrorCode.AllUrlsWithoutReason)]
    [InlineData("\"host_permissions\": [\"*://*/*\"]", ManifestErrorCode.AllUrlsWithoutReason)]
    [InlineData("\"host_permissions\": [\"ftp://example.org/*\"]", ManifestErrorCode.BadPattern)]
    [InlineData("\"host_permissions\": [\"file:///*\"]", ManifestErrorCode.BadPattern)]
    [InlineData("\"host_permissions\": [\"https://exa*mple.org/*\"]", ManifestErrorCode.BadPattern)]
    [InlineData("\"host_permissions\": [\"https://a.example/*\"], \"content_scripts\": [{ \"matches\": [\"https://b.example/*\"], \"js\": [\"c.js\"] }]", ManifestErrorCode.MatchOutsideHostPermissions)]
    [InlineData("\"host_permissions\": [\"https://a.example/*\"], \"content_scripts\": [{ \"matches\": [\"https://a.example/*\"], \"js\": [\"../c.js\"] }]", ManifestErrorCode.BadPath)]
    [InlineData("\"host_permissions\": [\"https://a.example/*\"], \"content_scripts\": [{ \"matches\": [\"https://a.example/*\"], \"js\": [\"c.js\"], \"run_at\": \"cuando_quiera\" }]", ManifestErrorCode.ContentScript)]
    [InlineData("\"host_permissions\": [\"https://a.example/*\"], \"content_scripts\": [{ \"matches\": [\"https://a.example/*\"], \"js\": [\"c.js\"], \"world\": \"MAIN\" }]", ManifestErrorCode.UnknownKey)]
    [InlineData("\"background\": { \"service_worker\": \"/abs/bg.js\" }", ManifestErrorCode.BadPath)]
    [InlineData("\"background\": { \"scripts\": [\"bg.js\"] }", ManifestErrorCode.Field)]
    [InlineData("\"declarative_net_request\": { \"rule_resources\": [{ \"id\": \"r\", \"path\": \"r.json\" }] }", ManifestErrorCode.Field)]
    public void What_is_not_in_api_level_1_is_rejected_with_a_clear_error(string extra, ManifestErrorCode expected)
    {
        var result = ManifestParser.Parse(With(extra));

        Assert.False(result.IsValid);
        Assert.Contains(expected, result.Errors.Select(e => e.Code));
        Assert.All(result.Errors, e => Assert.False(string.IsNullOrWhiteSpace(e.Message)));
    }

    [Fact]
    public void Content_scripts_without_host_permissions_are_rejected()
    {
        var codes = Codes(With("\"content_scripts\": [{ \"matches\": [\"https://a.example/*\"], \"js\": [\"c.js\"] }]"));
        Assert.Contains(ManifestErrorCode.HostPermissionsRequired, codes);
    }

    [Fact]
    public void All_urls_is_accepted_only_with_a_reason_that_the_user_will_see()
    {
        var result = ManifestParser.Parse("""
            { "manifest_version": 3, "name": "X", "version": "1.0",
              "ciron": { "min_version": "0.1", "all_urls_reason": "Oculta avisos de cookies en cualquier sitio" },
              "host_permissions": ["<all_urls>"] }
            """);

        Assert.True(result.IsValid);
        Assert.Contains(PermissionDescriptions.Describe(result.Manifest!), line => line.Contains("Oculta avisos de cookies", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("proxy")]
    [InlineData("privacy")]
    [InlineData("webRequest")]
    [InlineData("debugger")]
    [InlineData("nativeMessaging")]
    [InlineData("management")]
    [InlineData("cookies")]
    [InlineData("browsingData")]
    [InlineData("system.cpu")]
    [InlineData("geolocation")]
    public void PV15_permissions_that_could_reach_the_shield_or_the_device_are_never_granted(string permission)
    {
        var result = ManifestParser.Parse(With($"\"permissions\": [\"{permission}\"]"));

        Assert.False(result.IsValid);
        Assert.Contains(ManifestErrorCode.ForbiddenPermission, result.Errors.Select(e => e.Code));
    }

    [Fact]
    public void RF_EXT_03_every_level_1_permission_has_a_plain_text_in_both_languages()
    {
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "es", "en" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                foreach (var permission in ManifestParser.Level1Permissions)
                {
                    Assert.False(string.IsNullOrWhiteSpace(PermissionDescriptions.Text(permission)), permission);
                }
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es");
            var spanish = PermissionDescriptions.Text("storage");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.NotEqual(spanish, PermissionDescriptions.Text("storage"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }

    [Fact]
    public void Permission_list_names_the_sites()
    {
        var lines = PermissionDescriptions.Describe(ManifestParser.Parse(Full).Manifest!);

        Assert.Contains(lines, l => l.Contains("*.example.org", StringComparison.Ordinal));
        Assert.Equal(5, lines.Count); // Sites + four permissions.
    }

    [Theory]
    [InlineData("https://*.example.org/*", "https://www.example.org/a?b=1", true)]
    [InlineData("https://*.example.org/*", "https://example.org/", true)]
    [InlineData("https://*.example.org/*", "https://badexample.org/", false)]
    [InlineData("https://example.org/blog/*", "https://example.org/blog/2026/nota", true)]
    [InlineData("https://example.org/blog/*", "https://example.org/tienda", false)]
    [InlineData("*://example.org/*", "https://example.org/x", true)]
    [InlineData("*://example.org/*", "http://example.org/x", false)]
    [InlineData("<all_urls>", "https://cualquiera.example/x", true)]
    [InlineData("<all_urls>", "file:///etc/passwd", false)]
    [InlineData("https://example.org/*.html", "https://example.org/a/b.html", true)]
    public void Match_patterns(string pattern, string url, bool expected)
    {
        Assert.True(MatchPattern.TryParse(pattern, out var parsed));
        Assert.Equal(expected, parsed!.IsMatch(new Uri(url)));
    }
}
