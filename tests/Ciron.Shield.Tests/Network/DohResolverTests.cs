using System.Net;
using Ciron.Shield.Network;

namespace Ciron.Shield.Tests.Network;

/// <summary>DNS over HTTPS (RF-ESC-05): wire format, cache, fallback and no identifiers.</summary>
public class DohResolverTests
{
    private static readonly Uri First = new("https://192.0.2.1/dns-query");
    private static readonly Uri Second = new("https://192.0.2.2/dns-query");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void BuildQuery_IsARecursiveQuestionWithIdZero()
    {
        var query = DohResolver.BuildQuery("www.example.org", 1);

        byte[] expected =
        [
            0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0,
            3, (byte)'w', (byte)'w', (byte)'w',
            7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e',
            3, (byte)'o', (byte)'r', (byte)'g',
            0, 0, 1, 0, 1,
        ];
        Assert.Equal(expected, query);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a..b")]
    [InlineData("ñandú.example")]
    public void BuildQuery_InvalidName_Throws(string host)
    {
        Assert.Throws<IOException>(() => DohResolver.BuildQuery(host, 1));
    }

    [Fact]
    public void ParseAnswer_ReadsAddressesThroughCnameAndCompression()
    {
        var answer = Answer("www.example.org", 1, cname: true, (new byte[] { 93, 184, 216, 34 }, 300u), (new byte[] { 93, 184, 216, 35 }, 120u));

        var (addresses, ttl) = DohResolver.ParseAnswer(answer, 1);

        Assert.Equal([IPAddress.Parse("93.184.216.34"), IPAddress.Parse("93.184.216.35")], addresses);
        Assert.Equal(120u, ttl);
    }

    [Fact]
    public void ParseAnswer_NxDomain_IsEmpty()
    {
        var answer = Answer("no.example", 1, cname: false);
        answer[3] = 0x83;

        Assert.Empty(DohResolver.ParseAnswer(answer, 1).Addresses);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(40)]
    public void ParseAnswer_Truncated_Throws(int length)
    {
        var answer = Answer("www.example.org", 1, cname: false, (new byte[] { 1, 2, 3, 4 }, 60u));

        Assert.Throws<FormatException>(() => DohResolver.ParseAnswer(answer.AsSpan(0, length), 1));
    }

    [Fact]
    public async Task ResolveAsync_PostsWireFormatWithoutCookiesOrIdentifiers_AndCaches()
    {
        var handler = new StubHandler(_ => Answer("example.org", 1, cname: false, (new byte[] { 93, 184, 216, 34 }, 600u)));
        using var resolver = new DohResolver([First], handler);

        var first = await resolver.ResolveAsync("example.org", Token);
        var second = await resolver.ResolveAsync("EXAMPLE.org", Token);

        Assert.Equal([IPAddress.Parse("93.184.216.34")], first);
        Assert.Same(first, second);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("application/dns-message", request.ContentType);
        Assert.DoesNotContain(request.Headers, h => h is "Cookie" or "User-Agent" or "Referer");
    }

    [Fact]
    public async Task ResolveAsync_FirstResolverDown_UsesTheSecond()
    {
        var handler = new StubHandler(uri => uri == First
            ? throw new HttpRequestException("down")
            : Answer("example.org", 1, cname: false, (new byte[] { 1, 1, 1, 1 }, 60u)));
        using var resolver = new DohResolver([First, Second], handler);

        var addresses = await resolver.ResolveAsync("example.org", Token);

        Assert.Equal([IPAddress.Parse("1.1.1.1")], addresses);
    }

    [Fact]
    public async Task ResolveAsync_NoIpv4_AsksForIpv6()
    {
        var v6 = IPAddress.Parse("2606:4700::1111").GetAddressBytes();
        var handler = new StubHandler(_ => null);
        handler.Responder = (_, query) => query[^3] == 28
            ? Answer("example.org", 28, cname: false, (v6, 60u))
            : Answer("example.org", 1, cname: false);
        using var resolver = new DohResolver([First], handler);

        var addresses = await resolver.ResolveAsync("example.org", Token);

        Assert.Equal([IPAddress.Parse("2606:4700::1111")], addresses);
    }

    [Fact]
    public async Task ResolveAsync_AllResolversDownOrNameMissing_Throws()
    {
        using var down = new DohResolver([First, Second], new StubHandler(_ => throw new HttpRequestException("down")));
        using var missing = new DohResolver([First], new StubHandler(_ => Answer("no.example", 1, cname: false)));

        await Assert.ThrowsAsync<IOException>(() => down.ResolveAsync("example.org", Token));
        await Assert.ThrowsAsync<IOException>(() => missing.ResolveAsync("no.example", Token));
    }

    [Fact]
    public void DefaultEndpoints_AreHttpsAndAddressedByIp()
    {
        Assert.All(DohResolver.DefaultEndpoints, uri =>
        {
            Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
            Assert.True(IPAddress.TryParse(uri.Host, out _)); // No system DNS needed to reach the resolver.
        });
    }

    /// <summary>Builds a DNS answer: question, optional CNAME, then address records that point back with compression.</summary>
    private static byte[] Answer(string name, ushort type, bool cname, params (byte[] Address, uint Ttl)[] records)
    {
        var query = DohResolver.BuildQuery(name, type);
        using var stream = new MemoryStream();
        stream.Write(query);
        if (cname)
        {
            stream.Write([0xC0, 12, 0, 5, 0, 1, 0, 0, 0, 60, 0, 2, 0xC0, 12]);
        }

        foreach (var (address, ttl) in records)
        {
            stream.Write([0xC0, 12, (byte)(type >> 8), (byte)type, 0, 1]);
            stream.Write([(byte)(ttl >> 24), (byte)(ttl >> 16), (byte)(ttl >> 8), (byte)ttl]);
            stream.Write([0, (byte)address.Length]);
            stream.Write(address);
        }

        var bytes = stream.ToArray();
        bytes[2] = 0x81;
        bytes[3] = 0x80;
        var count = records.Length + (cname ? 1 : 0);
        bytes[6] = (byte)(count >> 8);
        bytes[7] = (byte)count;
        return bytes;
    }

    private sealed class StubHandler(Func<Uri, byte[]?> respond) : HttpMessageHandler
    {
        public Func<Uri, byte[], byte[]>? Responder { get; set; }

        public List<(HttpMethod Method, string? ContentType, List<string> Headers)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            Requests.Add((request.Method, request.Content.Headers.ContentType?.MediaType, request.Headers.Select(h => h.Key).ToList()));
            var bytes = Responder?.Invoke(request.RequestUri!, body) ?? respond(request.RequestUri!)!;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }
    }
}
