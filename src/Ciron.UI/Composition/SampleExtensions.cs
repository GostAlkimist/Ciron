using System.Reflection;
using System.Text.Json;
using Ciron.Extensions.Packaging;

namespace Ciron.UI.Composition;

/// <summary>A sample extension shipped inside Ciron, as an unsigned package.</summary>
public sealed record SampleExtension(string Name, string Description, byte[] Package);

/// <summary>
/// The sample extensions of samples/extensions, embedded so they can be tried on a phone without
/// copying files (RF-EXT-07). They are unsigned: they only install in developer mode, after the
/// same permission review as any other package.
/// </summary>
public static class SampleExtensions
{
    public static IReadOnlyList<SampleExtension> Load()
        => [.. EmbeddedExtensions.Load("ciron.samples/").Select(e => new SampleExtension(e.Name, e.Description, e.Package))];
}

/// <summary>An extension folder embedded in Ciron.UI, packed (unsigned).</summary>
public sealed record EmbeddedExtension(string Folder, string Name, string Description, byte[] Package);

public static class EmbeddedExtensions
{
    /// <summary>Every extension folder embedded under <paramref name="prefix"/> ("ciron.samples/" or "ciron.builtin/").</summary>
    public static IReadOnlyList<EmbeddedExtension> Load(string prefix)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        var assembly = typeof(EmbeddedExtensions).Assembly;
        var folders = new SortedDictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var path = resource[prefix.Length..].Replace('\\', '/');
            var slash = path.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (!folders.TryGetValue(path[..slash], out var files))
            {
                folders[path[..slash]] = files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            }

            files[path[(slash + 1)..]] = buffer.ToArray();
        }

        var extensions = new List<EmbeddedExtension>();
        foreach (var (folder, files) in folders)
        {
            if (!files.TryGetValue("manifest.json", out var manifest))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(manifest);
                var name = document.RootElement.GetProperty("name").GetString() ?? string.Empty;
                var description = document.RootElement.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                extensions.Add(new EmbeddedExtension(folder, name, description, CxtWriter.Pack(files)));
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // A damaged folder is simply not offered.
            }
        }

        return extensions;
    }
}
