using Ciron.Core.Storage;
using Ciron.Extensions.Management;

namespace Ciron.UI.Composition;

/// <summary>
/// Installed extensions in the encrypted database (CLAUDE.md rule 7): the package exactly as it
/// was verified, plus the user's choices. Deleting an extension deletes its stored data too (RF-EXT-04).
/// </summary>
public sealed class DatabaseExtensionRepository(EncryptedDatabase database) : IExtensionRepository
{
    private const string DeveloperModeKey = "extensions.developer";
    private const string BuiltInKey = "extensions.builtin.";

    private readonly KeyValueStore _settings = new(database);

    public bool DeveloperMode
    {
        get => _settings.Get(DeveloperModeKey) == "1";
        set
        {
            if (value)
            {
                _settings.Set(DeveloperModeKey, "1");
            }
            else
            {
                _settings.Delete(DeveloperModeKey);
            }
        }
    }

    public bool? GetBuiltInEnabled(string id) => _settings.Get(BuiltInKey + id) switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    public void SetBuiltInEnabled(string id, bool enabled) => _settings.Set(BuiltInKey + id, enabled ? "1" : "0");

    public IReadOnlyList<StoredExtension> LoadAll()
        => database.Query(
            "SELECT id, package, developer, enabled, site_access, sites FROM extensions ORDER BY id",
            r => new StoredExtension(
                r.GetString(0),
                (byte[])r.GetValue(1),
                r.GetInt64(2) != 0,
                r.GetInt64(3) != 0,
                Enum.IsDefined((SiteAccessMode)r.GetInt32(4)) ? (SiteAccessMode)r.GetInt32(4) : SiteAccessMode.OnClick,
                r.GetString(5).Split('\n', StringSplitOptions.RemoveEmptyEntries)));

    public void Save(StoredExtension extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        database.Execute(
            """
            INSERT INTO extensions(id, package, developer, enabled, site_access, sites)
            VALUES($id, $package, $developer, $enabled, $access, $sites)
            ON CONFLICT(id) DO UPDATE SET package = excluded.package, developer = excluded.developer,
                enabled = excluded.enabled, site_access = excluded.site_access, sites = excluded.sites
            """,
            ("$id", extension.Id),
            ("$package", extension.Package),
            ("$developer", extension.IsDeveloper ? 1 : 0),
            ("$enabled", extension.Enabled ? 1 : 0),
            ("$access", (int)extension.SiteAccess),
            ("$sites", string.Join('\n', extension.SelectedSites)));
    }

    public void Delete(string id)
        => database.InTransaction(() =>
        {
            database.Execute("DELETE FROM extension_data WHERE extension = $id", ("$id", id));
            database.Execute("DELETE FROM extensions WHERE id = $id", ("$id", id));
        });

    public void DeleteAll()
        => database.InTransaction(() =>
        {
            database.Execute("DELETE FROM extension_data");
            database.Execute("DELETE FROM extensions");
            _settings.Delete(DeveloperModeKey);
            database.Execute("DELETE FROM kv WHERE key LIKE $prefix", ("$prefix", BuiltInKey + "%"));
        });
}
