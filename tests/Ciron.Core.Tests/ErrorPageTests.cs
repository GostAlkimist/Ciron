using Ciron.Core.Navigation;
using Ciron.Engine;

namespace Ciron.Core.Tests;

/// <summary>Ciron's own error pages (RF-NAV-04).</summary>
public class ErrorPageTests
{
    [Fact]
    public void Build_CertificateError_HasNoWayToContinue()
    {
        var html = ErrorPage.Build(NavigationFailure.Certificate, new Uri("https://malo.example/"));

        Assert.DoesNotContain("<a ", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<button", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<form", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(NavigationFailure.Network)]
    [InlineData(NavigationFailure.Certificate)]
    public void Build_LoadsNothingFromTheNetwork(NavigationFailure failure)
    {
        var html = ErrorPage.Build(failure, new Uri("https://sitio.example/"));

        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", html, StringComparison.Ordinal);
        Assert.DoesNotContain("src=", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_EncodesHostAndHidesPathAndQuery()
    {
        var html = ErrorPage.Build(NavigationFailure.Network, new Uri("https://sitio.example/ruta/privada?clave=123"));

        Assert.Contains("sitio.example", html, StringComparison.Ordinal);
        Assert.DoesNotContain("privada", html, StringComparison.Ordinal);
        Assert.DoesNotContain("clave", html, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildShieldBlocked_ShowsEncodedReasonAndLoadsNothing()
    {
        var html = ErrorPage.BuildShieldBlocked("Tor <no> responde.");

        Assert.Contains("Tor &lt;no&gt; responde.", html, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<a ", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }
}
