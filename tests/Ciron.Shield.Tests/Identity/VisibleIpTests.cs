using System.Net;
using Ciron.Shield.Identity;

namespace Ciron.Shield.Tests.Identity;

/// <summary>Visible address and country for the Shield panel (RF-ESC-18), with no lookup service.</summary>
public class VisibleIpTests
{
    private const string GeoIp = """
        # formato de Tor: inicio,fin,país
        16777216,16777471,AU
        3114795008,3114860543,DE
        3232235520,3232301055,??
        linea,rota
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("1.0.0.0", "AU")]
    [InlineData("1.0.0.255", "AU")]
    [InlineData("1.0.1.0", null)]
    [InlineData("185.168.0.1", "DE")]
    [InlineData("::ffff:1.0.0.7", "AU")]
    [InlineData("192.168.1.1", null)]
    [InlineData("2001:db8::1", null)]
    [InlineData("0.0.0.1", null)]
    public void GeoIpTable_FindsTheCountryOfAnAddressOffline(string address, string? expected)
    {
        var table = GeoIpCountryTable.Parse(new StringReader(GeoIp));

        Assert.Equal(2, table.Count);
        Assert.Equal(expected, table.Lookup(IPAddress.Parse(address)));
    }

    [Fact]
    public void Parse_ReadsTorCheckAnswer()
    {
        var table = GeoIpCountryTable.Parse(new StringReader(GeoIp));

        var info = TorCheckIpSource.Parse("""{"IsTor":true,"IP":"185.168.0.1"}""", table);

        Assert.Equal(new VisibleIpInfo(IPAddress.Parse("185.168.0.1"), true, "DE"), info);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("[]")]
    [InlineData("""{"IsTor":true}""")]
    [InlineData("""{"IP":"no-es-ip"}""")]
    [InlineData("""{"IP":5}""")]
    public void Parse_UnexpectedAnswer_IsNull(string json)
    {
        Assert.Null(TorCheckIpSource.Parse(json));
    }

    [Fact]
    public async Task GetAsync_WithoutTunnel_AsksNothing()
    {
        var source = new TorCheckIpSource(() => null);

        Assert.Null(await source.GetAsync(Token));
    }

    [Fact]
    public async Task GetAsync_AsksOnlyTheTorCheckerOverHttps()
    {
        var handler = new Stub("""{"IsTor":false,"IP":"203.0.113.7"}""");
        var source = new TorCheckIpSource(() => new HttpClient(handler));

        var info = await source.GetAsync(Token);

        Assert.Equal(IPAddress.Parse("203.0.113.7"), info!.Address);
        Assert.False(info.IsTor);
        Assert.Null(info.CountryCode);
        Assert.Equal([new Uri("https://check.torproject.org/api/ip")], handler.Requests);
    }

    [Fact]
    public async Task GetAsync_ServerError_IsNull()
    {
        var source = new TorCheckIpSource(() => new HttpClient(new Stub(null)));

        Assert.Null(await source.GetAsync(Token));
    }

    private sealed class Stub(string? body) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
