using Ciron.Shield.Trackers;

namespace Ciron.Shield.Tests.Trackers;

/// <summary>Tracking parameters are removed and nothing else changes (RF-ESC-16, RF-NAV-06, PV-11).</summary>
public class TrackingParameterCleanerTests
{
    [Theory]
    [InlineData("https://tienda.example/p?id=5&utm_source=x", "https://tienda.example/p?id=5")]
    [InlineData("https://tienda.example/p?utm_source=x&utm_medium=y&utm_campaign=z", "https://tienda.example/p")]
    [InlineData("https://tienda.example/p?fbclid=abc&id=5&gclid=def", "https://tienda.example/p?id=5")]
    [InlineData("https://tienda.example/p?a=1&mc_eid=q&b=2#seccion", "https://tienda.example/p?a=1&b=2#seccion")]
    [InlineData("https://tienda.example/?UTM_Source=x&q=caf%C3%A9+con+leche", "https://tienda.example/?q=caf%C3%A9+con+leche")]
    [InlineData("https://tienda.example/p?msclkid=1&twclid=2&igshid=3&_hsenc=4&mkt_tok=5&yclid=6", "https://tienda.example/p")]
    [InlineData("https://tienda.example/p?utm_source", "https://tienda.example/p")]
    public void PV11_Clean_RemovesTrackingParametersOnly(string url, string expected)
    {
        Assert.Equal(expected, TrackingParameterCleaner.Clean(new Uri(url)).AbsoluteUri);
    }

    [Theory]
    [InlineData("https://tienda.example/p?id=5&orden=utm_source")]
    [InlineData("https://tienda.example/p?utmost=1&fbclidx=2")]
    [InlineData("https://tienda.example/utm_source=x/p")]
    [InlineData("https://tienda.example/p#utm_source=x")]
    [InlineData("https://tienda.example/")]
    public void Clean_LeavesOtherAddressesUntouched(string url)
    {
        var uri = new Uri(url);

        Assert.False(TrackingParameterCleaner.NeedsCleaning(uri));
        Assert.Same(uri, TrackingParameterCleaner.Clean(uri));
    }

    [Fact]
    public void Clean_IsIdempotent()
    {
        var once = TrackingParameterCleaner.Clean(new Uri("https://a.example/?x=1&gclid=2&utm_id=3"));

        Assert.False(TrackingParameterCleaner.NeedsCleaning(once));
    }
}
