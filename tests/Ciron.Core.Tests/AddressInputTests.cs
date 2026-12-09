using Ciron.Core.Navigation;

namespace Ciron.Core.Tests;

/// <summary>Address bar parsing for the Fase 0 prototype (RF-NAV-01 partial, RF-NAV-03).</summary>
public class AddressInputTests
{
    [Theory]
    [InlineData("https://example.org", "https://example.org/")]
    [InlineData("  example.org  ", "https://example.org/")]
    [InlineData("http://example.org/a?b=1", "https://example.org/a?b=1")]
    [InlineData("check.torproject.org/", "https://check.torproject.org/")]
    public void TryParse_WebAddress_ReturnsHttpsUri(string text, string expected)
    {
        Assert.True(AddressInput.TryParse(text, out var uri));
        Assert.Equal(expected, uri.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hola mundo")]
    [InlineData("localhost")]
    [InlineData("javascript://example.org/%0Aalert(1)")]
    [InlineData("file:///sdcard/secret.txt")]
    [InlineData("intent://scan/#Intent;scheme=zxing;end")]
    [InlineData("ftp://example.org")]
    public void TryParse_NotAWebAddress_ReturnsFalse(string? text)
    {
        Assert.False(AddressInput.TryParse(text, out _));
    }
}
