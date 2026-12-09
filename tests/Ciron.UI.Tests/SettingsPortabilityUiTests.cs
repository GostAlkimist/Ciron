using Ciron.Personalization;
using Ciron.UI.Resources;
using Ciron.UI.ViewModels;

namespace Ciron.UI.Tests;

/// <summary>The Settings screen export/import flow over the real preferences (RF-PER-08).</summary>
public class SettingsPortabilityUiTests
{
    [Fact]
    public async Task Export_then_import_on_a_fresh_profile_restores_the_settings()
    {
        var source = new PreferencesService();
        source.Update(p => p with { Theme = ThemeChoice.Dark, Accent = AccentChoice.Violet, DataSaver = true });
        var vm = new SettingsViewModel(source);

        byte[]? saved = null;
        vm.SaveArchive = bytes => { saved = bytes; return Task.FromResult(true); };
        vm.ArchivePassword = "clave larga de prueba";
        await vm.ExportSettingsCommand.ExecuteAsync(null);

        Assert.NotNull(saved);
        Assert.Equal(Strings.Set_Exported, vm.Message);
        Assert.Equal(string.Empty, vm.ArchivePassword); // The password is not kept around.

        // A fresh profile imports the file with the same password.
        var target = new PreferencesService();
        Assert.NotEqual(ThemeChoice.Dark, target.Current.Theme);
        var targetVm = new SettingsViewModel(target)
        {
            OpenArchive = () => Task.FromResult<byte[]?>(saved),
            ArchivePassword = "clave larga de prueba",
        };
        await targetVm.ImportSettingsCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Set_Imported, targetVm.Message);
        Assert.Equal(ThemeChoice.Dark, target.Current.Theme);
        Assert.Equal(AccentChoice.Violet, target.Current.Accent);
        Assert.True(target.Current.DataSaver);
    }

    [Fact]
    public async Task A_wrong_password_reports_an_error_and_changes_nothing()
    {
        var source = new PreferencesService();
        source.Update(p => p with { Theme = ThemeChoice.Dark });
        byte[]? saved = null;
        var exporter = new SettingsViewModel(source) { SaveArchive = b => { saved = b; return Task.FromResult(true); }, ArchivePassword = "la correcta" };
        await exporter.ExportSettingsCommand.ExecuteAsync(null);

        var target = new PreferencesService();
        var targetVm = new SettingsViewModel(target) { OpenArchive = () => Task.FromResult<byte[]?>(saved), ArchivePassword = "otra" };
        await targetVm.ImportSettingsCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Err_ArchiveBad, targetVm.Message);
        Assert.NotEqual(ThemeChoice.Dark, target.Current.Theme);
    }

    [Fact]
    public async Task Export_without_a_password_refuses()
    {
        var called = false;
        var vm = new SettingsViewModel(new PreferencesService()) { SaveArchive = _ => { called = true; return Task.FromResult(true); } };
        await vm.ExportSettingsCommand.ExecuteAsync(null);

        Assert.False(called);
        Assert.Equal(Strings.Err_PasswordNeeded, vm.Message);
    }
}
