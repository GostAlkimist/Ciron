using System.Globalization;
using System.Text.Json;
using Ciron.Extensions.Resources;

namespace Ciron.Extensions.Manifest;

/// <summary>Stable codes for tests; the message is for the user.</summary>
public enum ManifestErrorCode
{
    InvalidJson,
    ManifestVersion,
    Name,
    Version,
    MinVersion,
    NeedsNewerCiron,
    UnknownKey,
    UnknownPermission,
    Level2Permission,
    ForbiddenPermission,
    AllUrlsWithoutReason,
    BadPattern,
    HostPermissionsRequired,
    ContentScript,
    MatchOutsideHostPermissions,
    BadPath,
    Field,
}

public sealed record ManifestError(ManifestErrorCode Code, string Message);

public sealed record ManifestResult(ExtensionManifest? Manifest, IReadOnlyList<ManifestError> Errors)
{
    public bool IsValid => Manifest is not null && Errors.Count == 0;
}

/// <summary>
/// Reads and validates manifest.json (RF-EXT-03, RF-EXT-09). Whatever is not on the list of API
/// level 1 is rejected with a clear message: an extension can never be installed with a
/// capability Ciron does not implement or does not allow.
/// </summary>
public static class ManifestParser
{
    /// <summary>API level implemented by this version of Ciron.</summary>
    public const int ApiLevel = 1;

    /// <summary>Version of Ciron that extensions compare "ciron.min_version" against.</summary>
    public static Version CironVersion { get; } = new(0, 1, 0);

    /// <summary>The permission that lets background code use the network through the tunnel (RF-EXT-08).</summary>
    public const string NetworkPermission = "network";

    public static IReadOnlySet<string> Level1Permissions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "storage", "declarativeNetRequest", "contextMenus", "activeTab", NetworkPermission,
    };

    public static IReadOnlySet<string> Level2Permissions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "tabs", "scripting", "alarms", "notifications", "downloads",
    };

    /// <summary>Never granted, at any level: they would reach the Shield, the network stack or the real device (RF-EXT-09).</summary>
    public static IReadOnlySet<string> ForbiddenPermissions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "proxy", "privacy", "webRequest", "webRequestBlocking", "webRequestAuthProvider", "debugger", "nativeMessaging",
        "management", "browsingData", "cookies", "history", "bookmarks", "topSites", "geolocation", "system.cpu",
        "system.memory", "system.display", "system.storage", "identity", "vpnProvider", "dns", "certificateProvider",
        "contentSettings", "declarativeNetRequestFeedback", "webNavigation", "pageCapture", "tabCapture", "desktopCapture",
        "clipboardRead", "clipboardWrite", "enterprise.deviceAttributes", "fontSettings", "sessions", "userScripts",
        "unlimitedStorage", "background", "offscreen", "sidePanel", "ttsEngine", "processes", "declarativeNetRequestWithHostAccess",
    };

    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "manifest_version", "name", "version", "description", "author", "homepage_url", "icons", "ciron", "permissions",
        "host_permissions", "content_scripts", "background", "action", "declarative_net_request",
    };

    /// <summary>
    /// Permissions only extensions shipped inside Ciron may hold (RF-QR-06). A package from outside
    /// that asks for one is rejected like any unknown permission.
    /// </summary>
    public static IReadOnlySet<string> InternalPermissions { get; } = new HashSet<string>(StringComparer.Ordinal) { "linkAnalysis" };

    public static ManifestResult Parse(string? json) => Parse(json, builtIn: false);

    /// <param name="json">The manifest text.</param>
    /// <param name="builtIn">True only for extensions that are part of Ciron itself: allows <see cref="InternalPermissions"/>.</param>
    public static ManifestResult Parse(string? json, bool builtIn)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json ?? string.Empty, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return Fail(ManifestErrorCode.InvalidJson, ExtensionStrings.Err_Json);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Fail(ManifestErrorCode.InvalidJson, ExtensionStrings.Err_Json);
            }

            var errors = new List<ManifestError>();
            void Error(ManifestErrorCode code, string format, params object?[] args)
                => errors.Add(new ManifestError(code, string.Format(CultureInfo.CurrentCulture, format, args)));

            foreach (var property in root.EnumerateObject())
            {
                if (!AllowedKeys.Contains(property.Name))
                {
                    Error(ManifestErrorCode.UnknownKey, ExtensionStrings.Err_UnknownKey, property.Name);
                }
            }

            if (!root.TryGetProperty("manifest_version", out var mv) || mv.ValueKind != JsonValueKind.Number || !mv.TryGetInt32(out var mvValue) || mvValue != 3)
            {
                Error(ManifestErrorCode.ManifestVersion, ExtensionStrings.Err_ManifestVersion);
            }

            var name = String(root, "name")?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 80)
            {
                Error(ManifestErrorCode.Name, ExtensionStrings.Err_Name);
            }

            var version = ParseVersion(String(root, "version"));
            if (version is null)
            {
                Error(ManifestErrorCode.Version, ExtensionStrings.Err_Version);
            }

            Version? minVersion = null;
            string? allUrlsReason = null;
            if (root.TryGetProperty("ciron", out var ciron) && ciron.ValueKind == JsonValueKind.Object)
            {
                minVersion = ParseVersion(String(ciron, "min_version"));
                allUrlsReason = String(ciron, "all_urls_reason")?.Trim();
                foreach (var property in ciron.EnumerateObject())
                {
                    if (property.Name is not ("min_version" or "all_urls_reason"))
                    {
                        Error(ManifestErrorCode.UnknownKey, ExtensionStrings.Err_UnknownKey, "ciron." + property.Name);
                    }
                }
            }

            if (minVersion is null)
            {
                Error(ManifestErrorCode.MinVersion, ExtensionStrings.Err_MinVersion);
            }
            else if (minVersion > CironVersion)
            {
                Error(ManifestErrorCode.NeedsNewerCiron, ExtensionStrings.Err_NeedsNewerCiron, minVersion);
            }

            var permissions = new List<string>();
            foreach (var permission in Strings(root, "permissions", Error))
            {
                if (Level1Permissions.Contains(permission) || (builtIn && InternalPermissions.Contains(permission)))
                {
                    if (!permissions.Contains(permission))
                    {
                        permissions.Add(permission);
                    }
                }
                else if (Level2Permissions.Contains(permission))
                {
                    Error(ManifestErrorCode.Level2Permission, ExtensionStrings.Err_Level2Permission, permission);
                }
                else if (ForbiddenPermissions.Contains(permission))
                {
                    Error(ManifestErrorCode.ForbiddenPermission, ExtensionStrings.Err_ForbiddenPermission, permission);
                }
                else if (MatchPattern.TryParse(permission, out _))
                {
                    Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "permissions (host_permissions)");
                }
                else
                {
                    Error(ManifestErrorCode.UnknownPermission, ExtensionStrings.Err_UnknownPermission, permission);
                }
            }

            var hosts = new List<MatchPattern>();
            foreach (var text in Strings(root, "host_permissions", Error))
            {
                if (MatchPattern.TryParse(text, out var pattern))
                {
                    hosts.Add(pattern!);
                }
                else
                {
                    Error(ManifestErrorCode.BadPattern, ExtensionStrings.Err_BadPattern, text);
                }
            }

            if (hosts.Any(h => h.MatchesEveryHost) && string.IsNullOrWhiteSpace(allUrlsReason))
            {
                Error(ManifestErrorCode.AllUrlsWithoutReason, ExtensionStrings.Err_AllUrlsReason);
            }

            var scripts = ParseContentScripts(root, hosts, Error);
            if (hosts.Count == 0 && root.TryGetProperty("content_scripts", out var declared)
                && declared.ValueKind == JsonValueKind.Array && declared.GetArrayLength() > 0)
            {
                Error(ManifestErrorCode.HostPermissionsRequired, ExtensionStrings.Err_HostsRequired);
            }

            string? background = null;
            if (root.TryGetProperty("background", out var bg))
            {
                background = bg.ValueKind == JsonValueKind.Object ? Path(String(bg, "service_worker"), ".js", Error) : null;
                if (background is null)
                {
                    Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "background.service_worker");
                }
            }

            string? popup = null;
            string? actionTitle = null;
            if (root.TryGetProperty("action", out var action))
            {
                if (action.ValueKind != JsonValueKind.Object)
                {
                    Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "action");
                }
                else
                {
                    actionTitle = String(action, "default_title")?.Trim();
                    if (action.TryGetProperty("default_popup", out _))
                    {
                        popup = Path(String(action, "default_popup"), ".html", Error);
                    }
                }
            }

            var rules = new List<RuleResource>();
            if (root.TryGetProperty("declarative_net_request", out var dnr))
            {
                if (!permissions.Contains("declarativeNetRequest"))
                {
                    Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "declarative_net_request (permissions)");
                }

                if (dnr.ValueKind == JsonValueKind.Object && dnr.TryGetProperty("rule_resources", out var resources) && resources.ValueKind == JsonValueKind.Array)
                {
                    foreach (var resource in resources.EnumerateArray())
                    {
                        var id = resource.ValueKind == JsonValueKind.Object ? String(resource, "id") : null;
                        var path = resource.ValueKind == JsonValueKind.Object ? Path(String(resource, "path"), ".json", Error) : null;
                        if (string.IsNullOrWhiteSpace(id) || path is null)
                        {
                            Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "declarative_net_request.rule_resources");
                            continue;
                        }

                        var enabled = !resource.TryGetProperty("enabled", out var e) || e.ValueKind != JsonValueKind.False;
                        rules.Add(new RuleResource(id, path, enabled));
                    }
                }
                else
                {
                    Error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, "declarative_net_request.rule_resources");
                }
            }

            if (errors.Count > 0)
            {
                return new ManifestResult(null, errors);
            }

            return new ManifestResult(
                new ExtensionManifest
                {
                    Name = name!,
                    Version = version!,
                    Description = (String(root, "description") ?? string.Empty).Trim() is { Length: > 300 } d ? d[..300] : (String(root, "description") ?? string.Empty).Trim(),
                    MinCironVersion = minVersion!,
                    Permissions = permissions,
                    HostPermissions = hosts,
                    AllUrlsReason = allUrlsReason,
                    ContentScripts = scripts,
                    BackgroundScript = background,
                    PopupPage = popup,
                    ActionTitle = actionTitle,
                    RuleResources = rules,
                },
                []);
        }
    }

    /// <summary>Accepts only plain relative paths inside the package: no "..", no absolute paths, no back-slashes.</summary>
    public static bool IsSafePath(string? path)
        => !string.IsNullOrWhiteSpace(path)
           && path.Length <= 200
           && !path.StartsWith('/')
           && !path.Contains('\\', StringComparison.Ordinal)
           && !path.Contains(':', StringComparison.Ordinal)
           && !path.Contains('\0', StringComparison.Ordinal)
           && path.Split('/').All(part => part.Length > 0 && part != "." && part != "..");

    private static List<ContentScript> ParseContentScripts(JsonElement root, List<MatchPattern> hosts, Action<ManifestErrorCode, string, object?[]> error)
    {
        var scripts = new List<ContentScript>();
        if (!root.TryGetProperty("content_scripts", out var array))
        {
            return scripts;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, ["content_scripts"]);
            return scripts;
        }

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                error(ManifestErrorCode.ContentScript, ExtensionStrings.Err_ContentScript, ["?"]);
                continue;
            }

            foreach (var property in item.EnumerateObject())
            {
                if (property.Name is not ("matches" or "js" or "css" or "run_at"))
                {
                    error(ManifestErrorCode.UnknownKey, ExtensionStrings.Err_UnknownKey, ["content_scripts." + property.Name]);
                }
            }

            var matches = new List<MatchPattern>();
            foreach (var text in Strings(item, "matches", error))
            {
                if (!MatchPattern.TryParse(text, out var pattern))
                {
                    error(ManifestErrorCode.BadPattern, ExtensionStrings.Err_BadPattern, [text]);
                }
                else if (hosts.Count > 0 && !hosts.Any(pattern!.IsCoveredBy))
                {
                    // A content script can only act where the user was told it would (RF-EXT-03).
                    error(ManifestErrorCode.MatchOutsideHostPermissions, ExtensionStrings.Err_MatchOutsideHosts, [text]);
                }
                else
                {
                    matches.Add(pattern!);
                }
            }

            var js = Strings(item, "js", error).Select(p => Path(p, ".js", error)).OfType<string>().ToList();
            var css = Strings(item, "css", error).Select(p => Path(p, ".css", error)).OfType<string>().ToList();
            if (matches.Count == 0 || js.Count + css.Count == 0)
            {
                error(ManifestErrorCode.ContentScript, ExtensionStrings.Err_ContentScript, ["matches / js"]);
                continue;
            }

            var runAt = String(item, "run_at") switch
            {
                null or "document_idle" => (RunAt?)RunAt.DocumentIdle,
                "document_start" => RunAt.DocumentStart,
                "document_end" => RunAt.DocumentEnd,
                _ => null,
            };
            if (runAt is null)
            {
                error(ManifestErrorCode.ContentScript, ExtensionStrings.Err_ContentScript, ["run_at"]);
                continue;
            }

            scripts.Add(new ContentScript(matches, js, css, runAt.Value));
        }

        return scripts;
    }

    private static string? Path(string? path, string extension, Action<ManifestErrorCode, string, object?[]> error)
    {
        if (IsSafePath(path) && path!.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        error(ManifestErrorCode.BadPath, ExtensionStrings.Err_BadPath, [path ?? string.Empty]);
        return null;
    }

    private static string? String(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<string> Strings(JsonElement element, string name, Action<ManifestErrorCode, string, object?[]> error)
    {
        var result = new List<string>();
        if (!element.TryGetProperty(name, out var value))
        {
            return result;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, [name]);
            return result;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 and <= 300 } text)
            {
                result.Add(text);
            }
            else
            {
                error(ManifestErrorCode.Field, ExtensionStrings.Err_Field, [name]);
            }
        }

        return result;
    }

    private static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40)
        {
            return null;
        }

        var parts = text.Split('.');
        if (parts.Length is < 1 or > 4 || parts.Any(p => p.Length is 0 or > 9 || !p.All(char.IsAsciiDigit)))
        {
            return null;
        }

        var numbers = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).Concat([0, 0, 0]).Take(Math.Max(2, parts.Length)).ToArray();
        return numbers.Length switch
        {
            2 => new Version(numbers[0], numbers[1]),
            3 => new Version(numbers[0], numbers[1], numbers[2]),
            _ => new Version(numbers[0], numbers[1], numbers[2], numbers[3]),
        };
    }

    private static ManifestResult Fail(ManifestErrorCode code, string message)
        => new(null, [new ManifestError(code, message)]);
}
