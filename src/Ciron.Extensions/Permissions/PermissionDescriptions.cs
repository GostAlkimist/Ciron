using System.Globalization;
using Ciron.Extensions.Manifest;
using Ciron.Extensions.Resources;

namespace Ciron.Extensions.Permissions;

/// <summary>
/// What an extension asks for, in plain language, shown before installing (RF-EXT-03). Every
/// permission of API level 1 has a text; a test fails if one is missing.
/// </summary>
public static class PermissionDescriptions
{
    public static IReadOnlyList<string> Describe(ExtensionManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var lines = new List<string>();
        var hosts = string.Join(", ", manifest.HostPermissions.Where(h => !h.MatchesEveryHost).Select(h => h.HostText).Distinct());

        if (manifest.RequestsEveryHost)
        {
            lines.Add(string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Perm_all_urls, manifest.AllUrlsReason));
        }
        else if (hosts.Length > 0 && (manifest.ContentScripts.Count > 0 || manifest.Has("activeTab") || manifest.Has("declarativeNetRequest")))
        {
            lines.Add(string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Perm_hosts, hosts));
        }

        foreach (var permission in manifest.Permissions)
        {
            lines.Add(permission == ManifestParser.NetworkPermission
                ? manifest.RequestsEveryHost
                    ? string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Perm_network, "*")
                    : hosts.Length > 0
                        ? string.Format(CultureInfo.CurrentCulture, ExtensionStrings.Perm_network, hosts)
                        : ExtensionStrings.Perm_network_none
                : Text(permission));
        }

        if (lines.Count == 0)
        {
            lines.Add(ExtensionStrings.Perm_none);
        }

        return lines;
    }

    /// <summary>The text of a single API permission. Throws for a permission without text.</summary>
    public static string Text(string permission)
        => ExtensionStrings.ResourceManager.GetString("Perm_" + permission, CultureInfo.CurrentUICulture)
           ?? throw new ArgumentException($"Permission '{permission}' has no description.", nameof(permission));
}
