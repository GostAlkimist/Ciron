using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Ciron.Shield.Identity;

/// <summary>
/// Offline IPv4-to-country table in the format of Tor's "geoip" file: one "start,end,CC" line per
/// range, with addresses as decimal integers. Lookups are local; no service is contacted
/// (RF-ESC-18: the country is obtained without services that log the user).
/// </summary>
public sealed class GeoIpCountryTable
{
    private readonly uint[] _starts;
    private readonly uint[] _ends;
    private readonly string[] _codes;

    private GeoIpCountryTable(List<(uint Start, uint End, string Code)> ranges)
    {
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        _starts = [.. ranges.Select(r => r.Start)];
        _ends = [.. ranges.Select(r => r.End)];
        _codes = [.. ranges.Select(r => r.Code)];
    }

    public int Count => _starts.Length;

    public static GeoIpCountryTable Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var ranges = new List<(uint, uint, string)>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(',');
            if (parts.Length == 3
                && uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
                && uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var end)
                && start <= end
                && parts[2].Length == 2 && char.IsAsciiLetter(parts[2][0]) && char.IsAsciiLetter(parts[2][1])
                && parts[2] != "??")
            {
                ranges.Add((start, end, parts[2].ToUpperInvariant()));
            }
        }

        return new GeoIpCountryTable(ranges);
    }

    /// <summary>ISO 3166 code for an IPv4 address (or IPv4-mapped IPv6); null when unknown.</summary>
    public string? Lookup(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetwork || _starts.Length == 0)
        {
            return null;
        }

        var bytes = address.GetAddressBytes();
        var value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        var index = Array.BinarySearch(_starts, value);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return index >= 0 && value <= _ends[index] ? _codes[index] : null;
    }
}
