using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Ciron.Shield.Network;

public interface IDohResolver
{
    /// <summary>Resolves a host name to its addresses. Throws <see cref="IOException"/> when it cannot.</summary>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}

/// <summary>
/// DNS over HTTPS (RFC 8484, POST with wire format) against resolvers addressed by IP, so the
/// system resolver of the internet provider is never asked (RF-ESC-05). No cookies, no
/// identifiers; query ID is always 0 as the RFC recommends. Answers are cached in memory only.
/// </summary>
public sealed class DohResolver : IDohResolver, IDisposable
{
    /// <summary>Provisional resolver list (see docs/decisiones/P1.3-red-del-escudo.md).</summary>
    public static IReadOnlyList<Uri> DefaultEndpoints { get; } =
    [
        new("https://9.9.9.9/dns-query"),
        new("https://149.112.112.112/dns-query"),
    ];

    private static readonly TimeSpan MinTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxTtl = TimeSpan.FromMinutes(30);

    private readonly IReadOnlyList<Uri> _endpoints;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, (IReadOnlyList<IPAddress> Addresses, DateTime Expires)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public DohResolver()
        : this(DefaultEndpoints, CreateHandler())
    {
    }

    public DohResolver(IReadOnlyList<Uri> endpoints, HttpMessageHandler handler)
    {
        _endpoints = endpoints;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(host, out var cached) && cached.Expires > DateTime.UtcNow)
        {
            return cached.Addresses;
        }

        // IPv4 first; IPv6 only when the name has no A record.
        var (addresses, ttl) = await QueryAsync(host, 1, cancellationToken).ConfigureAwait(false);
        if (addresses.Count == 0)
        {
            (addresses, ttl) = await QueryAsync(host, 28, cancellationToken).ConfigureAwait(false);
        }

        if (addresses.Count == 0)
        {
            throw new IOException("The name does not exist.");
        }

        var life = TimeSpan.FromSeconds(Math.Clamp(ttl, MinTtl.TotalSeconds, MaxTtl.TotalSeconds));
        _cache[host] = (addresses, DateTime.UtcNow + life);
        return addresses;
    }

    public void Dispose() => _http.Dispose();

    private async Task<(IReadOnlyList<IPAddress> Addresses, uint Ttl)> QueryAsync(string host, ushort type, CancellationToken cancellationToken)
    {
        var query = BuildQuery(host, type);
        Exception? last = null;
        foreach (var endpoint in _endpoints)
        {
            try
            {
                using var content = new ByteArrayContent(query);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
                using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                return ParseAnswer(bytes, type);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                last = ex;
            }
        }

        throw new IOException("DNS over HTTPS did not answer.", last);
    }

    /// <summary>Builds a standard recursive query for one name and record type.</summary>
    public static byte[] BuildQuery(string host, ushort type)
    {
        var name = host.TrimEnd('.');
        using var stream = new MemoryStream();
        stream.Write([0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0]); // ID 0, RD, one question.
        foreach (var label in name.Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is 0 or > 63 || label.Any(c => c > 127))
            {
                throw new IOException("Invalid host name.");
            }

            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }

        stream.WriteByte(0);
        stream.Write([(byte)(type >> 8), (byte)type, 0, 1]); // QTYPE, QCLASS IN.
        return stream.ToArray();
    }

    /// <summary>Extracts the addresses of the wanted type and the smallest TTL from a DNS answer.</summary>
    public static (IReadOnlyList<IPAddress> Addresses, uint Ttl) ParseAnswer(ReadOnlySpan<byte> message, ushort type)
    {
        if (message.Length < 12)
        {
            throw new FormatException("Short DNS message.");
        }

        var rcode = message[3] & 0x0F;
        if (rcode == 3)
        {
            return ([], 0); // NXDOMAIN
        }

        if (rcode != 0)
        {
            throw new FormatException("DNS error " + rcode);
        }

        var questions = BinaryPrimitives.ReadUInt16BigEndian(message[4..]);
        var answers = BinaryPrimitives.ReadUInt16BigEndian(message[6..]);
        var offset = 12;
        for (var i = 0; i < questions; i++)
        {
            offset = SkipName(message, offset) + 4;
        }

        var addresses = new List<IPAddress>();
        var minTtl = uint.MaxValue;
        for (var i = 0; i < answers; i++)
        {
            offset = SkipName(message, offset);
            if (offset + 10 > message.Length)
            {
                throw new FormatException("Truncated DNS record.");
            }

            var recordType = BinaryPrimitives.ReadUInt16BigEndian(message[offset..]);
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(message[(offset + 4)..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(message[(offset + 8)..]);
            offset += 10;
            if (offset + length > message.Length)
            {
                throw new FormatException("Truncated DNS record.");
            }

            if (recordType == type && length == (type == 1 ? 4 : 16))
            {
                addresses.Add(new IPAddress(message.Slice(offset, length)));
                minTtl = Math.Min(minTtl, ttl);
            }

            offset += length;
        }

        return (addresses, addresses.Count == 0 ? 0 : minTtl);
    }

    private static int SkipName(ReadOnlySpan<byte> message, int offset)
    {
        while (true)
        {
            if (offset >= message.Length)
            {
                throw new FormatException("Truncated DNS name.");
            }

            var length = message[offset];
            if ((length & 0xC0) == 0xC0)
            {
                return offset + 2; // Compression pointer ends the name.
            }

            if (length == 0)
            {
                return offset + 1;
            }

            offset += length + 1;
        }
    }

    private static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };
}
