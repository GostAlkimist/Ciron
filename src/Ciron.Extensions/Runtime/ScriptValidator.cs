using Ciron.Extensions.Manifest;
using Ciron.Extensions.Resources;

namespace Ciron.Extensions.Runtime;

/// <summary>
/// Checks, before installing, that an extension's scripts and rule files can be loaded at all:
/// each script must be a complete strict-mode script on its own (so it cannot break out of the
/// scope Ciron runs it in), and each rule file must be a list of rules.
/// </summary>
public static class ScriptValidator
{
    /// <summary>The problem in plain words, or null when everything can be loaded.</summary>
    public static string? Validate(ExtensionManifest manifest, IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(files);
        var scripts = manifest.ContentScripts.SelectMany(c => c.Js).ToList();
        if (manifest.BackgroundScript is { } background)
        {
            scripts.Add(background);
        }

        foreach (var path in scripts.Distinct(StringComparer.Ordinal))
        {
            if (!files.TryGetValue(path, out var bytes))
            {
                continue; // Missing files are reported by the package reader.
            }

            try
            {
                Jint.Engine.PrepareScript(System.Text.Encoding.UTF8.GetString(bytes), path, strict: true);
            }
            catch (Exception e) when (e is Acornima.ParseErrorException or Jint.JintException or InvalidOperationException)
            {
                return string.Format(System.Globalization.CultureInfo.CurrentCulture, ExtensionStrings.Pkg_BadScript, path);
            }
        }

        foreach (var rules in manifest.RuleResources)
        {
            if (files.TryGetValue(rules.Path, out var bytes) && !DeclarativeRuleSet.IsValid(System.Text.Encoding.UTF8.GetString(bytes)))
            {
                return string.Format(System.Globalization.CultureInfo.CurrentCulture, ExtensionStrings.Pkg_BadRules, rules.Path);
            }
        }

        return null;
    }
}
