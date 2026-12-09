using System.Text.Json.Nodes;
using Ciron.Shield.Fingerprint;

namespace Ciron.LeakTests;

/// <summary>
/// PV-07 (profile coherence) at data level: the published Android profile must not contradict
/// itself. The on-device part (fingerprint.html in two phones) is manual, see docs/fase0/P0.4-informe.md.
/// </summary>
public class PV07_ProfileCoherenceTests
{
    private static readonly JsonObject Values = UniformProfile.Load("android-v1", chromeMajor: 140).Values;

    [Fact]
    public void PV07_UserAgentAndPlatformsAgree()
    {
        var ua = Values["userAgent"]!.GetValue<string>();

        Assert.Contains("Linux; Android", ua, StringComparison.Ordinal);
        Assert.Contains(" Mobile ", ua, StringComparison.Ordinal);
        Assert.StartsWith("Linux arm", Values["platform"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Android", Values["userAgentData"]!["platform"]!.GetValue<string>());
        Assert.True(Values["userAgentData"]!["mobile"]!.GetValue<bool>());
        Assert.StartsWith(
            ua.Split("Android ")[1].Split(';')[0],
            Values["userAgentData"]!["platformVersion"]!.GetValue<string>(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void PV07_LanguageAndTimeZoneAreFixed()
    {
        Assert.Equal("es", Values["language"]!.GetValue<string>());
        Assert.Equal("es", Values["languages"]![0]!.GetValue<string>());
        Assert.Equal("UTC", Values["timeZone"]!.GetValue<string>());
    }

    [Fact]
    public void PV07_AcceptLanguageListsTheSameLanguagesAsJavaScript()
    {
        var header = Values["acceptLanguage"]!.GetValue<string>().Split(',').Select(part => part.Split(';')[0]);
        var languages = Values["languages"]!.AsArray().Select(l => l!.GetValue<string>());

        Assert.Equal(languages, header);
    }

    [Fact]
    public void PV07_ClientHintBrandsCarryTheUserAgentVersion()
    {
        var profile = UniformProfile.Load("android-v1", chromeMajor: 140);

        Assert.Contains("Chrome/" + profile.ClientHints.FullVersion, profile.UserAgent, StringComparison.Ordinal);
        Assert.All(
            profile.ClientHints.Brands.Where(b => !b.Brand.Contains("Not", StringComparison.Ordinal)),
            b => Assert.Equal("140", b.MajorVersion));
        Assert.Equal(profile.ClientHints.Platform, Values["userAgentData"]!["platform"]!.GetValue<string>());
        Assert.True(profile.ClientHints.Mobile);
    }

    [Fact]
    public void PV07_HardwareValuesMatchSrsProposal()
    {
        Assert.Equal(4, Values["hardwareConcurrency"]!.GetValue<int>());
        Assert.Equal(4, Values["deviceMemory"]!.GetValue<int>());
    }

    [Fact]
    public void PV07_ScreensAreAShortSortedListOfPhoneSizes()
    {
        var screens = Values["screens"]!.AsArray().Select(s => s!.AsObject()).ToList();

        Assert.InRange(screens.Count, 1, 4);
        Assert.Equal(screens.OrderBy(s => s["width"]!.GetValue<int>()), screens);
        Assert.All(screens, s =>
        {
            Assert.InRange(s["width"]!.GetValue<int>(), 320, 480);
            Assert.True(s["height"]!.GetValue<int>() > s["width"]!.GetValue<int>());
            Assert.InRange(s["devicePixelRatio"]!.GetValue<double>(), 1.5, 4);
        });
    }
}
