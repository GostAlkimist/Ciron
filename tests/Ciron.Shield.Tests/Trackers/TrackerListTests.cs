using System.Diagnostics;
using Ciron.Shield.Trackers;

namespace Ciron.Shield.Tests.Trackers;

/// <summary>Domain filter (RF-ESC-15) and its speed target (RNF-REN-04: median of 1 ms or less).</summary>
public class TrackerListTests
{
    [Fact]
    public void Parse_AcceptsDomainsHostsLinesAndAdblockDomainRules()
    {
        var list = TrackerList.Parse("""
            ! Title: prueba
            ! Version: 2026.12.01
            # comentario
            rastreador.example
            0.0.0.0 anuncios.example
            127.0.0.1 medidor.example # nota
            ||pixel.example^
            ||con-opciones.example^$third-party
            ||con-ruta.example/px.gif
            /regla-generica/
            192.168.0.1 router.example
            no_es_dominio
            @@||bueno.pixel.example^
            """);

        Assert.Equal(4, list.Count);
        Assert.Equal("2026.12.01", list.Version);
        Assert.True(list.IsTracker("rastreador.example"));
        Assert.True(list.IsTracker("anuncios.example"));
        Assert.True(list.IsTracker("medidor.example"));
        Assert.True(list.IsTracker("pixel.example"));
        Assert.False(list.IsTracker("con-opciones.example"));
        Assert.False(list.IsTracker("con-ruta.example"));
        Assert.False(list.IsTracker("router.example"));
    }

    [Theory]
    [InlineData("rastreador.example", "rastreador.example")]
    [InlineData("cdn.rastreador.example", "rastreador.example")]
    [InlineData("A.B.RASTREADOR.example", "rastreador.example")]
    [InlineData("rastreador.example.", "rastreador.example")]
    [InlineData("norastreador.example", null)]
    [InlineData("example", null)]
    [InlineData("rastreador.example.org", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Match_CoversTheDomainAndItsSubdomainsOnly(string? host, string? expected)
    {
        var list = TrackerList.Parse("rastreador.example");

        Assert.Equal(expected, list.Match(host));
    }

    [Fact]
    public void Match_ExceptionWinsForItsSubtree()
    {
        var list = TrackerList.Parse("pixel.example\n@@||bueno.pixel.example^");

        Assert.True(list.IsTracker("malo.pixel.example"));
        Assert.False(list.IsTracker("bueno.pixel.example"));
        Assert.False(list.IsTracker("cdn.bueno.pixel.example"));
    }

    [Fact]
    public void Union_KeepsBothListsAndTheNewerVersion()
    {
        var builtIn = TrackerList.Parse("! Version: 1\na.example");
        var update = TrackerList.Parse("! Version: 2\nb.example");

        var both = builtIn.Union(update);

        Assert.True(both.IsTracker("a.example"));
        Assert.True(both.IsTracker("b.example"));
        Assert.Equal("2", both.Version);
    }

    [Fact]
    public void BuiltInList_LoadsAndHasNoBrokenLines()
    {
        var list = TrackerShield.LoadBuiltInList();

        Assert.InRange(list.Count, 150, 5000);
        Assert.NotNull(list.Version);
        Assert.True(list.IsTracker("www.google-analytics.com"));
        Assert.False(list.IsTracker("wikipedia.org"));
        Assert.False(list.IsTracker("duckduckgo.com"));
    }

    [Fact]
    public void Match_MedianIsFarBelowOneMillisecond_With200kDomains_RNF_REN_04()
    {
        var text = string.Join('\n', Enumerable.Range(0, 200_000).Select(i => $"t{i}.rastreo{i % 977}.example"));
        var list = TrackerList.Parse(text);
        string[] hosts =
        [
            "a.b.c.t150000.rastreo529.example", "www.sitio-normal.example", "cdn.t7.rastreo7.example",
            "un.host.muy.largo.con.muchos.niveles.que.no.esta.example", "t199999.rastreo691.example",
        ];
        foreach (var host in hosts)
        {
            list.Match(host); // Warm up.
        }

        var samples = new double[2001];
        for (var i = 0; i < samples.Length; i++)
        {
            var start = Stopwatch.GetTimestamp();
            list.Match(hosts[i % hosts.Length]);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(samples);
        var median = samples[samples.Length / 2];
        TestContext.Current.SendDiagnosticMessage($"Median lookup: {median * 1000:0.00} µs over {list.Count} domains");
        Assert.Equal(200_000, list.Count);
        Assert.True(median <= 1.0, $"Median {median} ms");
    }
}
