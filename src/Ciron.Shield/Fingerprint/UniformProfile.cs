using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ciron.Engine;

namespace Ciron.Shield.Fingerprint;

/// <summary>
/// A published uniform profile (src/Ciron.Shield/Fingerprint/profiles/*.json) and the uniform.js
/// script built from it (RF-ESC-08, RF-ESC-09, RF-ESC-10). Values are never read from the device:
/// only the WebView major version fills the User-Agent template, so the UA stays coherent with
/// the features the engine really has.
/// </summary>
public sealed class UniformProfile
{
    private const string ProfilePlaceholder = "/*__CIRON_PROFILE__*/null";
    private const string SeedPlaceholder = "/*__CIRON_SEED__*/0";
    private const string WorkerPlaceholder = "/*__CIRON_WORKER__*/\"\"";

    private readonly JsonObject _json;

    private UniformProfile(JsonObject json)
    {
        _json = json;
        UserAgent = json["userAgentTemplate"]!.GetValue<string>();
        _json["userAgent"] = UserAgent;
        _json.Remove("userAgentTemplate");
        _json.Remove("description");

        var uaData = json["userAgentData"]!.AsObject();
        var fullVersion = uaData["fullVersion"]!.GetValue<string>();
        ClientHints = new ClientHints(
            [.. uaData["brands"]!.AsArray().Select(b => new ClientHintBrand(
                b!["brand"]!.GetValue<string>(),
                b["version"]!.GetValue<string>(),
                b["version"]!.GetValue<string>() + fullVersion[fullVersion.IndexOf('.', StringComparison.Ordinal)..]))],
            fullVersion,
            uaData["platform"]!.GetValue<string>(),
            uaData["platformVersion"]!.GetValue<string>(),
            uaData["model"]!.GetValue<string>(),
            uaData["mobile"]!.GetValue<bool>(),
            uaData["architecture"]!.GetValue<string>(),
            uaData["bitness"]!.GetValue<string>());
        AcceptLanguage = json["acceptLanguage"]!.GetValue<string>();
        NavigationHeaders = json["globalPrivacyControl"]?.GetValue<bool>() == true
            ? new Dictionary<string, string> { ["Sec-GPC"] = "1" }
            : new Dictionary<string, string>();
    }

    public string Id => _json["id"]!.GetValue<string>();

    /// <summary>The uniform User-Agent for the engine (header and navigator.userAgent).</summary>
    public string UserAgent { get; }

    /// <summary>Uniform Client Hints for the engine: same brands and versions as in JavaScript (RF-ESC-11).</summary>
    public ClientHints ClientHints { get; }

    /// <summary>The fixed Accept-Language header value (RF-ESC-10).</summary>
    public string AcceptLanguage { get; }

    /// <summary>First language of <see cref="AcceptLanguage"/>, e.g. "es": the locale the engine must use.</summary>
    public string PrimaryLanguage => AcceptLanguage.Split(',', ';')[0];

    /// <summary>Headers added to navigations Ciron starts, e.g. Sec-GPC (RF-ESC-12).</summary>
    public IReadOnlyDictionary<string, string> NavigationHeaders { get; }

    /// <summary>The profile as JavaScript sees it (what fingerprint.html must report).</summary>
    public JsonObject Values => (JsonObject)_json.DeepClone();

    /// <summary>Loads a profile shipped with Ciron, e.g. "android-v1".</summary>
    public static UniformProfile Load(string id, int chromeMajor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chromeMajor, 1);
        using var stream = OpenResource($"profiles/{id}.json");
        using var reader = new StreamReader(stream);

        // Only the engine's major version is filled in, everywhere it appears (UA and Client Hints).
        var text = reader.ReadToEnd()
            .Replace("{chromeMajor}", chromeMajor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var json = JsonNode.Parse(text)?.AsObject()
            ?? throw new InvalidDataException($"Profile '{id}' is empty.");
        return new UniformProfile(json);
    }

    /// <summary>Reads the major version from a WebView/Chrome version such as "131.0.6778.135".</summary>
    public static int ParseChromeMajor(string? version, int fallback)
    {
        var major = version?.Split('.')[0];
        return int.TryParse(major, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
    }

    /// <summary>A fresh seed for one app session (never stored, never per visit).</summary>
    public static uint NewSessionSeed() => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));

    /// <summary>uniform.js with this profile and the session seed filled in.</summary>
    public string BuildScript(uint sessionSeed)
    {
        using var stream = OpenResource("uniform.js");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd();
        if (!template.Contains(ProfilePlaceholder, StringComparison.Ordinal)
            || !template.Contains(SeedPlaceholder, StringComparison.Ordinal)
            || !template.Contains(WorkerPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidDataException("uniform.js lost its placeholders.");
        }

        var profileJson = _json.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        var seed = sessionSeed.ToString(CultureInfo.InvariantCulture);

        // The worker patch gets the same profile and seed; it is embedded as a JS string literal
        // so the page-side script can inject it into every worker it spawns (RF-ESC-15).
        var workerSource = BuildWorkerSource(profileJson, seed);
        var workerLiteral = JsonSerializer.Serialize(workerSource);

        return template
            .Replace(ProfilePlaceholder, profileJson, StringComparison.Ordinal)
            .Replace(SeedPlaceholder, seed, StringComparison.Ordinal)
            .Replace(WorkerPlaceholder, workerLiteral, StringComparison.Ordinal);
    }

    private static string BuildWorkerSource(string profileJson, string seed)
    {
        using var stream = OpenResource("uniform-worker.js");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd();
        if (!template.Contains(ProfilePlaceholder, StringComparison.Ordinal) || !template.Contains(SeedPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidDataException("uniform-worker.js lost its placeholders.");
        }

        return template
            .Replace(ProfilePlaceholder, profileJson, StringComparison.Ordinal)
            .Replace(SeedPlaceholder, seed, StringComparison.Ordinal);
    }

    private static Stream OpenResource(string relativePath)
    {
        var name = "Ciron.Shield.Fingerprint." + relativePath.Replace('/', '.');
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Embedded resource '{name}' not found.");
    }
}
