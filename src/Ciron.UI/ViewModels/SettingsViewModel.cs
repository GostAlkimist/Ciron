using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ciron.Personalization;
using Ciron.UI.Resources;

namespace Ciron.UI.ViewModels;

/// <summary>One row of a list in Settings (a search engine or a quick link).</summary>
public sealed class SettingsItemViewModel(string title, string detail, bool isDefault, Action? use, Action remove)
{
    public string Title { get; } = title;

    public string Detail { get; } = detail;

    public bool IsDefault { get; } = isDefault;

    public bool CanUse => use is not null && !IsDefault;

    public string DefaultText => Strings.Set_Search_Default;

    public string UseText => Strings.Set_Search_MakeDefault;

    public string RemoveText => Strings.Set_Search_Remove;

    public string UseName => $"{Strings.Set_Search_MakeDefault}: {Title}";

    public string RemoveName => $"{Strings.Set_Search_Remove}: {Title}";

    public IRelayCommand UseCommand { get; } = new RelayCommand(() => use?.Invoke());

    public IRelayCommand RemoveCommand { get; } = new RelayCommand(remove);
}

/// <summary>
/// Settings screen (CU-05, RF-PER-01..07). Every change is applied and saved at once through
/// <see cref="PreferencesService"/>; nothing here reaches sites (CLAUDE.md rule 9).
/// </summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly PreferencesService _preferences;
    private bool _loading;

    public SettingsViewModel(PreferencesService preferences)
    {
        _preferences = preferences;
        Load();
    }

    public string TitleText => Strings.Set_Title;

    public string CloseText => Strings.Set_Close;

    public string NoteText => Strings.Set_Note;

    public string AppearanceText => Strings.Set_Appearance;

    public string ThemeLabel => Strings.Set_Theme;

    public IReadOnlyList<string> ThemeOptions => [Strings.Set_Theme_System, Strings.Set_Theme_Light, Strings.Set_Theme_Dark];

    public string AccentLabel => Strings.Set_Accent;

    public IReadOnlyList<string> AccentOptions =>
        [Strings.Set_Accent_Crimson, Strings.Set_Accent_Blue, Strings.Set_Accent_Green, Strings.Set_Accent_Violet, Strings.Set_Accent_Amber];

    public string ToolbarLabel => Strings.Set_Toolbar;

    public IReadOnlyList<string> ToolbarOptions => [Strings.Set_Toolbar_Bottom, Strings.Set_Toolbar_Top];

    public string TextSizeLabel => string.Format(CultureInfo.CurrentCulture, Strings.Set_TextSize, Math.Round(TextScale * 100));

    public string TextSizeHelp => Strings.Set_TextSize_Help;

    public double MinTextScale => UserPreferences.MinTextScale;

    public double MaxTextScale => UserPreferences.MaxTextScale;

    public string HighContrastText => Strings.Set_HighContrast;

    public string LanguageLabel => Strings.Set_Language;

    public IReadOnlyList<string> LanguageOptions => [Strings.Set_Language_System, Strings.Set_Language_Es, Strings.Set_Language_En];

    public string LanguageHelp => Strings.Set_Language_Help;

    public string SearchText => Strings.Set_Search;

    public string SearchNameLabel => Strings.Set_Search_Name;

    public string SearchTemplateLabel => Strings.Set_Search_Template;

    public string SearchAddText => Strings.Set_Search_Add;

    public string SearchAddDefaultText => Strings.Set_Search_AddDefault;

    public string HomeText => Strings.Set_Home;

    public IReadOnlyList<string> HomeOptions => [Strings.Set_Home_Links, Strings.Set_Home_Blank, Strings.Set_Home_Url];

    public string HomeAddressLabel => Strings.Set_Home_Address;

    public string HomeSaveText => Strings.Set_Home_Save;

    public string LinkTitleLabel => Strings.Set_Link_Title;

    public string LinkAddressLabel => Strings.Set_Link_Address;

    public string LinkAddText => Strings.Set_Link_Add;

    public string PagesText => Strings.Set_Pages;

    public string DataSaverText => Strings.Set_DataSaver;

    public string DataSaverHelp => Strings.Set_DataSaver_Help;

    public string DarkenText => Strings.Set_Darken;

    public string DarkenHelp => Strings.Set_Darken_Help;

    public ObservableCollection<SettingsItemViewModel> SearchEngines { get; } = [];

    public ObservableCollection<SettingsItemViewModel> QuickLinks { get; } = [];

    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial int AccentIndex { get; set; }

    [ObservableProperty]
    public partial int ToolbarIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextSizeLabel))]
    public partial double TextScale { get; set; }

    [ObservableProperty]
    public partial bool HighContrast { get; set; }

    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomeUrl), nameof(IsHomeLinks))]
    public partial int HomeIndex { get; set; }

    public bool IsHomeUrl => HomeIndex == (int)HomePageKind.Url;

    public bool IsHomeLinks => HomeIndex == (int)HomePageKind.QuickLinks;

    [ObservableProperty]
    public partial string HomeUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DataSaver { get; set; }

    [ObservableProperty]
    public partial bool DarkenPages { get; set; }

    [ObservableProperty]
    public partial string NewEngineName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewEngineTemplate { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool NewEngineDefault { get; set; } = true;

    [ObservableProperty]
    public partial string NewLinkTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewLinkAddress { get; set; } = string.Empty;

    /// <summary>Result of the last action, in plain words (announced to screen readers).</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Password that protects the exported archive (RF-PER-08). Never persisted.</summary>
    [ObservableProperty]
    public partial string ArchivePassword { get; set; } = string.Empty;

    public string PortabilityText => Strings.Set_Portability;

    public string PortabilityHelp => Strings.Set_Portability_Help;

    public string PasswordLabel => Strings.Set_Password;

    public string ExportText => Strings.Set_Export;

    public string ImportText => Strings.Set_Import;

    /// <summary>Set by the view: offers the encrypted bytes to save, returns true if the user kept them.</summary>
    public Func<byte[], Task<bool>>? SaveArchive { get; set; }

    /// <summary>Set by the view: lets the user pick an exported file and returns its bytes (null if cancelled).</summary>
    public Func<Task<byte[]?>>? OpenArchive { get; set; }

    /// <summary>Reads the current preferences into the screen (also after a language change).</summary>
    public void Load()
    {
        _loading = true;
        try
        {
            var p = _preferences.Current;
            ThemeIndex = (int)p.Theme;
            AccentIndex = (int)p.Accent;
            ToolbarIndex = (int)p.Toolbar;
            TextScale = p.TextScale;
            HighContrast = p.HighContrast;
            LanguageIndex = (int)p.Language;
            HomeIndex = (int)p.HomePage;
            HomeUrl = p.HomeUrl;
            DataSaver = p.DataSaver;
            DarkenPages = p.DarkenPages;

            SearchEngines.Clear();
            foreach (var engine in p.SearchEngines)
            {
                var name = engine.Name;
                SearchEngines.Add(new SettingsItemViewModel(
                    name,
                    engine.Template,
                    name == p.DefaultSearchEngine,
                    () => Change(x => x with { DefaultSearchEngine = name }),
                    () => Report(_preferences.RemoveSearchEngine(name))));
            }

            QuickLinks.Clear();
            foreach (var link in p.QuickLinks)
            {
                var captured = link;
                QuickLinks.Add(new SettingsItemViewModel(
                    link.Title,
                    link.Address,
                    isDefault: false,
                    use: null,
                    () => Change(x => x with { QuickLinks = x.QuickLinks.Remove(captured) })));
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Texts follow the interface language at once (RF-PER-07).</summary>
    public void RefreshTexts()
    {
        Load();
        OnPropertyChanged(string.Empty);
    }

    partial void OnThemeIndexChanged(int value) => Change(p => p with { Theme = (ThemeChoice)Math.Max(0, value) });

    partial void OnAccentIndexChanged(int value) => Change(p => p with { Accent = (AccentChoice)Math.Max(0, value) });

    partial void OnToolbarIndexChanged(int value) => Change(p => p with { Toolbar = (ToolbarPosition)Math.Max(0, value) });

    partial void OnTextScaleChanged(double value) => Change(p => p with { TextScale = Math.Round(value * 20) / 20 });

    partial void OnHighContrastChanged(bool value) => Change(p => p with { HighContrast = value });

    partial void OnLanguageIndexChanged(int value) => Change(p => p with { Language = (UiLanguage)Math.Max(0, value) });

    partial void OnDataSaverChanged(bool value) => Change(p => p with { DataSaver = value });

    partial void OnDarkenPagesChanged(bool value) => Change(p => p with { DarkenPages = value });

    partial void OnHomeIndexChanged(int value)
    {
        var kind = (HomePageKind)Math.Max(0, value);
        if (kind != HomePageKind.Url)
        {
            Change(p => p with { HomePage = kind });
        }
        else if (!_loading && PreferencesValidator.IsHttpsAddress(HomeUrl))
        {
            Report(_preferences.SetHomeUrl(HomeUrl));
        }
    }

    [RelayCommand]
    private void SaveHomeUrl() => Report(_preferences.SetHomeUrl(HomeUrl), reload: true);

    [RelayCommand]
    private void AddSearchEngine()
    {
        var error = _preferences.AddSearchEngine(NewEngineName, NewEngineTemplate, NewEngineDefault);
        if (error == PreferenceError.None)
        {
            NewEngineName = string.Empty;
            NewEngineTemplate = string.Empty;
        }

        Report(error);
    }

    [RelayCommand]
    private void AddQuickLink()
    {
        var error = _preferences.AddQuickLink(NewLinkTitle, NewLinkAddress);
        if (error == PreferenceError.None)
        {
            NewLinkTitle = string.Empty;
            NewLinkAddress = string.Empty;
        }

        Report(error);
    }

    [RelayCommand]
    private async Task ExportSettingsAsync()
    {
        if (ArchivePassword.Length == 0)
        {
            Message = Strings.Err_PasswordNeeded;
            return;
        }

        if (SaveArchive is null)
        {
            return;
        }

        var bytes = SettingsArchive.Encrypt(_preferences.Export(), ArchivePassword);
        if (await SaveArchive(bytes).ConfigureAwait(true))
        {
            ArchivePassword = string.Empty;
            Message = Strings.Set_Exported;
        }
    }

    [RelayCommand]
    private async Task ImportSettingsAsync()
    {
        if (ArchivePassword.Length == 0)
        {
            Message = Strings.Err_PasswordNeeded;
            return;
        }

        if (OpenArchive is null)
        {
            return;
        }

        var bytes = await OpenArchive().ConfigureAwait(true);
        if (bytes is null)
        {
            return;
        }

        var json = SettingsArchive.Decrypt(bytes, ArchivePassword);
        if (json is null || !_preferences.Import(json))
        {
            Message = Strings.Err_ArchiveBad;
            return;
        }

        ArchivePassword = string.Empty;
        Message = Strings.Set_Imported;
        Load();
    }

    private void Change(Func<UserPreferences, UserPreferences> change)
    {
        if (_loading)
        {
            return;
        }

        _preferences.Update(change);
        Message = string.Empty;
        // Rebuild after the current input event finishes. Rebuilding the list in the middle of the
        // tap that triggered it (the "Usar"/remove button lives inside the very list being cleared)
        // can upset input handling on Android; posting lets the tap complete first.
        Avalonia.Threading.Dispatcher.UIThread.Post(Load);
    }

    private void Report(PreferenceError error, bool reload = true)
    {
        Message = error switch
        {
            PreferenceError.None => Strings.Set_Saved,
            PreferenceError.NameRequired => Strings.Err_NameRequired,
            PreferenceError.NameTaken => Strings.Err_NameTaken,
            PreferenceError.TemplateNeedsPlaceholder => Strings.Err_TemplatePlaceholder,
            PreferenceError.LastSearchEngine => Strings.Err_LastEngine,
            _ => Strings.Err_Https,
        };
        if (reload && error == PreferenceError.None)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Load);
        }
    }
}
