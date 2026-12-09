using Ciron.Shield.Fingerprint;

namespace Ciron.Shield.Tests;

/// <summary>Building and applying the uniform profile (RF-ESC-08, RF-ESC-09, RF-ESC-10; CLAUDE.md rule 5).</summary>
public class UniformProfileTests
{
    [Fact]
    public void Load_AndroidV1_FillsChromeMajorInUserAgent()
    {
        var profile = UniformProfile.Load("android-v1", chromeMajor: 142);

        Assert.Equal("android-v1", profile.Id);
        Assert.Contains("Chrome/142.0.0.0 Mobile", profile.UserAgent, StringComparison.Ordinal);
        Assert.DoesNotContain("{chromeMajor}", profile.UserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildScript_ReplacesPlaceholdersWithProfileAndSeed()
    {
        var profile = UniformProfile.Load("android-v1", chromeMajor: 142);

        var script = profile.BuildScript(sessionSeed: 123456789);

        Assert.DoesNotContain("__CIRON_PROFILE__", script, StringComparison.Ordinal);
        Assert.DoesNotContain("__CIRON_SEED__", script, StringComparison.Ordinal);
        Assert.Contains("const SEED = 123456789;", script, StringComparison.Ordinal);
        Assert.Contains("\"hardwareConcurrency\":4", script, StringComparison.Ordinal);
        Assert.Contains("Linux armv8l", script, StringComparison.Ordinal);
    }

    [Fact]
    public void FingerprintShield_Apply_SetsIdentityAndInjectsUniformScriptFirst()
    {
        var engine = new FakeBrowserEngine();
        var profile = UniformProfile.Load("android-v1", chromeMajor: 142);

        new FingerprintShield(profile, sessionSeed: 7).Apply(engine);
        engine.AddDocumentStartScript("/* extension */");

        Assert.Equal(profile.UserAgent, engine.UserAgent);
        Assert.Same(profile.ClientHints, engine.ClientHints);
        Assert.Equal("1", engine.NavigationHeaders!["Sec-GPC"]);
        Assert.Equal(2, engine.Scripts.Count);
        Assert.Contains("Ciron uniform profile", engine.Scripts[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Load_FillsTheEngineMajorVersionInUserAgentAndClientHints()
    {
        var profile = UniformProfile.Load("android-v1", chromeMajor: 142);

        Assert.Contains("Chrome/142.0.0.0", profile.UserAgent, StringComparison.Ordinal);
        Assert.Equal("142.0.0.0", profile.ClientHints.FullVersion);
        Assert.Contains(profile.ClientHints.Brands, b => b is { Brand: "Chromium", MajorVersion: "142", FullVersion: "142.0.0.0" });
        Assert.DoesNotContain("{chromeMajor}", profile.Values.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("es", profile.PrimaryLanguage);
    }

    [Theory]
    [InlineData("131.0.6778.135", 131)]
    [InlineData("142", 142)]
    [InlineData(null, 120)]
    [InlineData("", 120)]
    [InlineData("beta", 120)]
    public void ParseChromeMajor_ReadsMajorOrFallsBack(string? version, int expected)
    {
        Assert.Equal(expected, UniformProfile.ParseChromeMajor(version, fallback: 120));
    }

    [Fact]
    public void NewSessionSeed_IsNotConstant()
    {
        var seeds = Enumerable.Range(0, 8).Select(_ => UniformProfile.NewSessionSeed()).Distinct().Count();

        Assert.True(seeds > 1);
    }
}
