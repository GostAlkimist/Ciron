using Ciron.Shield.Fingerprint;

namespace Ciron.LeakTests;

/// <summary>
/// PV-08 (headers) at data level: nothing the Shield hands to the engine for headers can carry
/// the device model or the app package (RF-ESC-10, RF-ESC-11, RF-ESC-12). What the WebView finally
/// sends is checked on a phone (docs/fase1/P1.4-informe.md).
/// </summary>
public class PV08_HeaderTests
{
    private static readonly UniformProfile Profile = UniformProfile.Load("android-v1", chromeMajor: 140);

    private static IEnumerable<string> EverythingSentInHeaders()
    {
        yield return Profile.UserAgent;
        yield return Profile.AcceptLanguage;
        yield return Profile.ClientHints.Platform;
        yield return Profile.ClientHints.PlatformVersion;
        yield return Profile.ClientHints.Model;
        yield return Profile.ClientHints.Architecture;
        yield return Profile.ClientHints.FullVersion;
        foreach (var brand in Profile.ClientHints.Brands)
        {
            yield return brand.Brand;
            yield return brand.FullVersion;
        }

        foreach (var (name, value) in Profile.NavigationHeaders)
        {
            yield return name;
            yield return value;
        }
    }

    [Fact]
    public void PV08_NoHeaderValueNamesTheAppOrItsPackage()
    {
        Assert.All(EverythingSentInHeaders(), value =>
        {
            Assert.DoesNotContain("ciron", value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("arcasoft", value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("; wv", value, StringComparison.Ordinal); // WebView marker of the real UA.
            Assert.DoesNotContain("Version/4.0", value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void PV08_ModelIsTheGenericOneEverywhere()
    {
        // "K" is the fixed model token of reduced Chrome User-Agents: the same for every phone.
        Assert.Contains("(Linux; Android 10; K)", Profile.UserAgent, StringComparison.Ordinal);
        Assert.Equal("K", Profile.ClientHints.Model);
        Assert.Equal(string.Empty, Profile.ClientHints.Architecture);
    }

    [Fact]
    public void PV08_AcceptLanguageIsFixedAndGpcIsSent()
    {
        Assert.Equal("es,en-US;q=0.9", Profile.AcceptLanguage);
        Assert.Equal("1", Profile.NavigationHeaders["Sec-GPC"]);
        Assert.True(Profile.Values["globalPrivacyControl"]!.GetValue<bool>());
    }

    [Fact]
    public void PV08_HeadersDoNotDependOnTheDevice()
    {
        // The only input is the engine's major version; everything else is the published profile.
        var again = UniformProfile.Load("android-v1", chromeMajor: 140);

        Assert.Equal(Profile.UserAgent, again.UserAgent);
        Assert.Equal(Profile.ClientHints.Brands, again.ClientHints.Brands);
        Assert.Equal(Profile.AcceptLanguage, again.AcceptLanguage);
    }
}
