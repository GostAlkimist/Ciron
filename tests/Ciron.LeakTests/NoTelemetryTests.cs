using System.Reflection;

namespace Ciron.LeakTests;

/// <summary>
/// RES-03 / RNF-PRI-01: Ciron ships no telemetry, analytics or crash-reporting SDK.
/// Checks every Ciron assembly and everything it loads transitively.
/// </summary>
public class NoTelemetryTests
{
    private static readonly string[] CironAssemblies =
    [
        "Ciron.Core",
        "Ciron.Engine",
        "Ciron.Shield",
        "Ciron.Personalization",
        "Ciron.Extensions",
        "Ciron.UI",
    ];

    private static readonly string[] TelemetryPrefixes =
    [
        "Microsoft.ApplicationInsights",
        "Microsoft.AppCenter",
        "OpenTelemetry",
        "Sentry",
        "Bugsnag",
        "Mindscape.Raygun",
        "Firebase",
        "Xamarin.Firebase",
        "Xamarin.GooglePlayServices",
        "Segment",
        "Mixpanel",
        "Amplitude",
        "AvaloniaUI.DiagnosticsSupport",
    ];

    [Fact]
    public void CironAssemblies_ReferenceNo_TelemetrySdk()
    {
        var offenders = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<AssemblyName>(CironAssemblies.Select(n => new AssemblyName(n)));

        while (pending.Count > 0)
        {
            var name = pending.Dequeue();
            if (name.Name is null || !seen.Add(name.Name))
            {
                continue;
            }

            if (TelemetryPrefixes.Any(p => name.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                offenders.Add(name.Name);
                continue;
            }

            Assembly assembly;
            try
            {
                assembly = Assembly.Load(name);
            }
            catch (FileNotFoundException)
            {
                continue; // Framework facades not present in the test output.
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                pending.Enqueue(reference);
            }
        }

        Assert.Empty(offenders);
    }
}
