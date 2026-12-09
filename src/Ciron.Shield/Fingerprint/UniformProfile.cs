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

    private readonly JsonObject _json;

    private UniformProfile(JsonObject json, int chromeMajor)
    {
        _json = json;
        UserAgent = json["userAgentTemplate"]!.GetValue<string>()
            .Replace("{chromeMajor}", chromeMajor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        _json["userAgent"] = UserAgent;
        _json.Remove("userAgentTemplate");
        _json.Remove("description");
    }

    public string Id => _json["id"]!.GetValue<string>();

    /// <summary>The uniform User-Agent for the engine (header and navigator.userAgent).</summary>
    public string UserAgent { get; }

    /// <summary>The profile as JavaScript sees it (what fingerprint.html must report).</summary>
    public JsonObject Values => (JsonObject)_json.DeepClone();

    /// <summary>Loads a profile shipped with Ciron, e.g. "android-v1".</summary>
    public static UniformProfile Load(string id, int chromeMajor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chromeMajor, 1);
        using var stream = OpenResource($"profiles/{id}.json");
        var json = JsonNode.Parse(stream)?.AsObject()
            ?? throw new InvalidDataException($"Profile '{id}' is empty.");
        return new UniformProfile(json, chromeMajor);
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
        if (!template.Contains(ProfilePlaceholder, StringComparison.Ordinal) || !template.Contains(SeedPlaceholder, StringComparison.Ordinal))
        {
            throw new InvalidDataException("uniform.js lost its placeholders.");
        }

        return template
            .Replace(ProfilePlaceholder, _json.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), StringComparison.Ordinal)
            .Replace(SeedPlaceholder, sessionSeed.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// Applies the profile to the engine: User-Agent and the uniform script, which must be the
    /// FIRST document-start script (CLAUDE.md rule 5).
    /// </summary>
    public void ApplyTo(IBrowserEngine engine, uint sessionSeed)
    {
        ArgumentNullException.ThrowIfNull(engine);
        engine.SetUserAgent(UserAgent);
        engine.AddDocumentStartScript(BuildScript(sessionSeed));
    }

    private static Stream OpenResource(string relativePath)
    {
        var name = "Ciron.Shield.Fingerprint." + relativePath.Replace('/', '.');
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Embedded resource '{name}' not found.");
    }
}
