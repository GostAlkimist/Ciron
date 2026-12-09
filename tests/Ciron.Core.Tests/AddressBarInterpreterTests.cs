using Ciron.Core.Navigation;

namespace Ciron.Core.Tests;

/// <summary>URL or search (RF-NAV-01) and HTTPS upgrade (RF-NAV-03).</summary>
public class AddressBarInterpreterTests
{
    private readonly AddressBarInterpreter _bar = new(new SearchEngine("Prueba", "https://buscar.example/?q=%s"));

    [Theory]
    [InlineData("univalle.edu.co", "https://univalle.edu.co/")]
    [InlineData("https://example.org", "https://example.org/")]
    [InlineData("  example.org/ruta?x=1  ", "https://example.org/ruta?x=1")]
    [InlineData("http://ejemplo.com", "https://ejemplo.com/")]
    [InlineData("http://ejemplo.com:8080/a", "https://ejemplo.com:8080/a")]
    [InlineData("example.org:8443", "https://example.org:8443/")]
    [InlineData("192.168.1.1", "https://192.168.1.1/")]
    [InlineData("localhost:3000", "https://localhost:3000/")]
    public void Interpret_Address_IsUrlOverHttps(string text, string expected)
    {
        var result = _bar.Interpret(text);

        Assert.Equal(AddressKind.Url, result.Kind);
        Assert.Equal(expected, result.Uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("clima cali", "https://buscar.example/?q=clima%20cali")]
    [InlineData("ciron", "https://buscar.example/?q=ciron")]
    [InlineData("¿qué es tor?", "https://buscar.example/?q=%C2%BFqu%C3%A9%20es%20tor%3F")]
    [InlineData("3.14", "https://buscar.example/?q=3.14")]
    [InlineData("hola.", "https://buscar.example/?q=hola.")]
    [InlineData("a&b=c", "https://buscar.example/?q=a%26b%3Dc")]
    public void Interpret_Words_IsSearchInConfiguredEngine(string text, string expected)
    {
        var result = _bar.Interpret(text);

        Assert.Equal(AddressKind.Search, result.Kind);
        Assert.Equal(expected, result.Uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript://example.org/%0Aalert(1)")]
    [InlineData("file:///sdcard/secret.txt")]
    [InlineData("intent://scan/#Intent;scheme=zxing;end")]
    [InlineData("data:text/html,<script>1</script>")]
    [InlineData("content://media/external")]
    public void Interpret_EmptyOrRefusedScheme_IsInvalid(string? text)
    {
        var result = _bar.Interpret(text);

        Assert.Equal(AddressKind.Invalid, result.Kind);
        Assert.Null(result.Uri);
    }

    [Theory]
    [InlineData("https://duckduckgo.com/?q=%s", true)]
    [InlineData("http://inseguro.example/?q=%s", false)]
    [InlineData("https://sin-marcador.example/", false)]
    [InlineData(null, false)]
    public void SearchEngine_IsValidTemplate_NeedsHttpsAndPlaceholder(string? template, bool expected)
    {
        Assert.Equal(expected, SearchEngine.IsValidTemplate(template));
    }
}
