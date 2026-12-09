using Ciron.Engine;

namespace Ciron.Shield.Fingerprint;

/// <summary>
/// Layers 2 and 3 of the Escudo Espejo for one app session: the uniform profile in JavaScript
/// (RF-ESC-08, RF-ESC-09) and the uniform identity in headers (RF-ESC-10, RF-ESC-11, RF-ESC-12).
/// One noise seed per session, shared by every tab (never per visit).
/// </summary>
public sealed class FingerprintShield
{
    private readonly string _script;

    public FingerprintShield(UniformProfile profile, uint sessionSeed)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Profile = profile;
        _script = profile.BuildScript(sessionSeed);
    }

    public UniformProfile Profile { get; }

    /// <summary>
    /// Applies the profile to a new engine. Must run before any other document-start script is
    /// added: the uniform script is the FIRST one (CLAUDE.md rule 5).
    /// </summary>
    public void Apply(IBrowserEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        engine.SetUserAgent(Profile.UserAgent);
        engine.SetClientHints(Profile.ClientHints);
        engine.SetNavigationHeaders(Profile.NavigationHeaders);
        engine.AddDocumentStartScript(_script);
    }
}
