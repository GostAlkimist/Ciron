using Ciron.Shield.Fingerprint;

namespace Ciron.Shield.Tests;

/// <summary>Every tab engine is born behind the Shield (RF-ESC-01, RF-ESC-08, CLAUDE.md rule 5).</summary>
public class ShieldedEngineFactoryTests
{
    [Fact]
    public void Create_ProtectsEngineAndInjectsUniformProfileFirst()
    {
        var inner = new FakeEngineFactory();
        var shield = new ShieldController(new FakeShieldNetwork());
        var profile = UniformProfile.Load("android-v1", chromeMajor: 140);
        var factory = new ShieldedEngineFactory(inner, shield, new FingerprintShield(profile, sessionSeed: 9));

        var engine = (FakeBrowserEngine)factory.Create("tab-1");
        engine.AddDocumentStartScript("/* extension */");

        Assert.True(engine.FireRequest()); // Shield not Active: blocked.
        Assert.Equal(profile.UserAgent, engine.UserAgent);
        Assert.Contains("Ciron uniform profile", engine.Scripts[0], StringComparison.Ordinal);
        Assert.Equal("/* extension */", engine.Scripts[1]);
    }

    [Fact]
    public void Create_TwoTabs_ShareTheSessionSeed()
    {
        var factory = new ShieldedEngineFactory(
            new FakeEngineFactory(),
            new ShieldController(new FakeShieldNetwork()),
            new FingerprintShield(UniformProfile.Load("android-v1", chromeMajor: 140), sessionSeed: 77));

        var a = (FakeBrowserEngine)factory.Create("a");
        var b = (FakeBrowserEngine)factory.Create("b");

        Assert.Equal(a.Scripts[0], b.Scripts[0]);
        Assert.Contains("const SEED = 77;", a.Scripts[0], StringComparison.Ordinal);
    }
}
