using System.Text.Json;
using Ciron.Shield.Qr;
using Ciron.Shield.Trackers;
using ZXing;
using ZXing.QrCode;

namespace Ciron.Shield.Tests.Qr;

/// <summary>PV-12 and unit tests of the link/QR analyzer (RF-QR-01..04).</summary>
public class LinkAnalyzerTests
{
    private sealed record Case(int Id, string Content, string Level, string[] Findings, string? Clean);

    private sealed record CaseFile(string[] MaliciousDomains, Case[] Cases);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static CaseFile LoadCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "qr-cases.json");
        return JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), Json)!;
    }

    [Fact]
    public void PV12_all_twenty_cases_get_the_expected_verdict()
    {
        var file = LoadCases();
        Assert.Equal(20, file.Cases.Length);
        var analyzer = new LinkAnalyzer(TrackerList.Parse(string.Join('\n', file.MaliciousDomains)));

        var failures = new List<string>();
        foreach (var c in file.Cases)
        {
            var verdict = analyzer.Analyze(c.Content);
            var findings = verdict.Reasons.Select(r => r.Finding.ToString()).Order().ToArray();
            var expected = c.Findings.Order().ToArray();
            if (verdict.Level.ToString() != c.Level
                || !findings.SequenceEqual(expected)
                || verdict.CleanUri?.AbsoluteUri != c.Clean)
            {
                failures.Add($"#{c.Id} {c.Content}: {verdict.Level} [{string.Join(',', findings)}] {verdict.CleanUri?.AbsoluteUri}");
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    [Fact]
    public void PV12_cases_survive_a_real_qr_round_trip()
    {
        // Encode each case as a QR image, decode it from pixels and analyze the decoded text.
        var file = LoadCases();
        var analyzer = new LinkAnalyzer(TrackerList.Parse(string.Join('\n', file.MaliciousDomains)));
        foreach (var c in file.Cases)
        {
            var (pixels, size) = RenderQr(c.Content);
            var decoded = QrDecoder.DecodeRgba(pixels, size, size);
            Assert.Equal(c.Content, decoded);
            Assert.Equal(c.Level, analyzer.Analyze(decoded).Level.ToString());
        }
    }

    [Fact]
    public void Decoder_returns_null_without_a_code()
    {
        var blank = new byte[64 * 64 * 4];
        Array.Fill(blank, (byte)255);
        Assert.Null(QrDecoder.DecodeRgba(blank, 64, 64));
        Assert.Null(QrDecoder.DecodeRgba(new byte[10], 64, 64));
    }

    [Fact]
    public void Decoder_reads_packed_argb_pixels()
    {
        var (rgba, size) = RenderQr("https://example.org/qr");
        var pixels = new int[size * size];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = unchecked((int)0xFF000000) | (rgba[i * 4] << 16) | (rgba[(i * 4) + 1] << 8) | rgba[(i * 4) + 2];
        }

        Assert.Equal("https://example.org/qr", QrDecoder.DecodeArgbPixels(pixels, size, size));
    }

    [Fact]
    public void Dangerous_links_cannot_be_opened()
    {
        var verdict = new LinkAnalyzer().Analyze("https://paypa1.example/");
        Assert.False(verdict.CanOpen);
        Assert.Null(verdict.CleanUri);
    }

    [Fact]
    public void Suspicious_links_can_be_opened_after_the_warning()
    {
        var verdict = new LinkAnalyzer().Analyze("https://bit.ly/abc");
        Assert.True(verdict.CanOpen);
        Assert.Equal(LinkVerdictLevel.Suspicious, verdict.Level);
    }

    [Theory]
    [InlineData("https://google.com/")]
    [InlineData("https://accounts.google.com/")]
    [InlineData("https://www.paypal.com/co/home")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://docs.github.com/es")]
    public void Real_well_known_sites_are_not_flagged(string url)
    {
        var verdict = new LinkAnalyzer().Analyze(url);
        Assert.Equal(LinkVerdictLevel.Safe, verdict.Level);
        Assert.Empty(verdict.Reasons);
    }

    [Theory]
    [InlineData("https://rnicrosoft.example/")]
    [InlineData("https://secure-paypa1.example/")]
    [InlineData("https://faceb00k.login.example/")]
    [InlineData("https://nеtflix.example/")]
    public void Lookalikes_are_dangerous(string url)
    {
        var verdict = new LinkAnalyzer().Analyze(url);
        Assert.Equal(LinkVerdictLevel.Dangerous, verdict.Level);
        Assert.Contains(verdict.Reasons, r => r.Finding == LinkFinding.Lookalike);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("hola")]
    [InlineData("https://")]
    [InlineData("foo:bar")]
    public void Non_links_are_refused(string? content)
    {
        var verdict = new LinkAnalyzer().Analyze(content);
        Assert.False(verdict.CanOpen);
    }

    [Fact]
    public void Very_long_content_is_refused()
    {
        var verdict = new LinkAnalyzer().Analyze("https://example.org/" + new string('a', 5000));
        Assert.False(verdict.CanOpen);
        Assert.Contains(verdict.Reasons, r => r.Finding == LinkFinding.TooLong);
    }

    [Fact]
    public void Host_with_port_and_no_scheme_is_a_link()
    {
        var verdict = new LinkAnalyzer().Analyze("example.org:8443/x");
        Assert.Equal("https://example.org:8443/x", verdict.CleanUri?.AbsoluteUri);
    }

    [Fact]
    public void Built_in_malicious_list_loads()
    {
        Assert.NotNull(LinkAnalyzer.LoadBuiltInMaliciousList());
    }

    [Fact]
    public void Analyzer_has_no_network_dependencies()
    {
        // RF-QR-04: the analysis is local. The type must not hold or receive anything able to connect.
        var type = typeof(LinkAnalyzer);
        var members = type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                                     | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            .Select(f => f.FieldType)
            .Concat(type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType));
        Assert.DoesNotContain(members, t => t.Namespace is not null
            && (t.Namespace.StartsWith("System.Net.Http", StringComparison.Ordinal)
                || t.Namespace.StartsWith("System.Net.Sockets", StringComparison.Ordinal)));
    }

    private static (byte[] Pixels, int Size) RenderQr(string content)
    {
        const int size = 400;
        var matrix = new QRCodeWriter().encode(
            content,
            BarcodeFormat.QR_CODE,
            size,
            size,
            new Dictionary<EncodeHintType, object> { [EncodeHintType.CHARACTER_SET] = "UTF-8" });
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var v = matrix[x, y] ? (byte)0 : (byte)255;
                var i = ((y * size) + x) * 4;
                pixels[i] = v;
                pixels[i + 1] = v;
                pixels[i + 2] = v;
                pixels[i + 3] = 255;
            }
        }

        return (pixels, size);
    }
}
