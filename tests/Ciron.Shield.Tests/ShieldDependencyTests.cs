using System.Reflection;

namespace Ciron.Shield.Tests;

/// <summary>
/// Guards the allowed dependencies of Ciron.Shield (skill ciron-arquitectura, RES-02):
/// the Shield may only see Ciron.Engine, never the UI, Core or a platform.
/// </summary>
public class ShieldDependencyTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Ciron.Core",
        "Ciron.UI",
        "Ciron.Personalization",
        "Ciron.Extensions",
        "Ciron.Android",
        "Ciron.Desktop",
        "Avalonia",
        "Mono.Android",
    ];

    [Fact]
    public void ShieldAssembly_References_NoForbiddenAssembly()
    {
        var shield = Assembly.Load("Ciron.Shield");

        var forbidden = shield.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(forbidden);
    }
}
