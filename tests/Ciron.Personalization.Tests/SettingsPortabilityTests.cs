using Ciron.Personalization;

namespace Ciron.Personalization.Tests;

/// <summary>Settings export/import to an encrypted, password-protected file (RF-PER-08).</summary>
public class SettingsPortabilityTests
{
    [Fact]
    public void Importing_on_another_device_reproduces_the_settings()
    {
        // Device A: change several settings and export encrypted.
        var a = new PreferencesService();
        a.Update(p => p with { Theme = ThemeChoice.Dark, Accent = AccentChoice.Violet, DataSaver = true, TextScale = 1.3 });
        a.AddSearchEngine("Mi buscador", "https://b.example/?q=%s", makeDefault: true);
        var file = SettingsArchive.Encrypt(a.Export(), "clave larga de prueba");

        // Device B: fresh, import with the password.
        var b = new PreferencesService();
        Assert.NotEqual(ThemeChoice.Dark, b.Current.Theme);

        var json = SettingsArchive.Decrypt(file, "clave larga de prueba");
        Assert.NotNull(json);
        Assert.True(b.Import(json));

        Assert.Equal(ThemeChoice.Dark, b.Current.Theme);
        Assert.Equal(AccentChoice.Violet, b.Current.Accent);
        Assert.True(b.Current.DataSaver);
        Assert.Equal(1.3, b.Current.TextScale);
        Assert.Equal("Mi buscador", b.Current.DefaultSearchEngine);
        Assert.Contains(b.Current.SearchEngines, e => e.Template == "https://b.example/?q=%s");
    }

    [Fact]
    public void A_wrong_password_does_not_open_the_file()
    {
        var file = SettingsArchive.Encrypt(new PreferencesService().Export(), "la correcta");
        Assert.Null(SettingsArchive.Decrypt(file, "otra distinta"));
    }

    [Fact]
    public void An_altered_file_does_not_open()
    {
        var file = SettingsArchive.Encrypt(new PreferencesService().Export(), "clave");
        file[^1] ^= 0xFF; // Flip a byte of the ciphertext.
        Assert.Null(SettingsArchive.Decrypt(file, "clave"));
    }

    [Fact]
    public void A_file_that_is_not_ours_is_rejected()
    {
        Assert.Null(SettingsArchive.Decrypt([1, 2, 3, 4, 5], "clave"));
        Assert.Null(SettingsArchive.Decrypt(new byte[64], "clave"));
    }

    [Fact]
    public void The_file_carries_no_readable_settings()
    {
        var a = new PreferencesService();
        a.AddSearchEngine("SecretoBuscador", "https://secreto.example/?q=%s", makeDefault: true);
        var file = SettingsArchive.Encrypt(a.Export(), "clave");
        var text = System.Text.Encoding.UTF8.GetString(file);
        Assert.DoesNotContain("SecretoBuscador", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto.example", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Importing_invalid_settings_fails_and_changes_nothing()
    {
        var service = new PreferencesService();
        var before = service.Current.Theme;
        Assert.False(service.Import("no es json"));
        Assert.False(service.Import(null));
        Assert.Equal(before, service.Current.Theme);
    }
}
