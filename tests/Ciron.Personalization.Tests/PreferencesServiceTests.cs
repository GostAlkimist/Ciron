namespace Ciron.Personalization.Tests;

/// <summary>RF-PER-01..07: preferences, validation and persistence.</summary>
public class PreferencesServiceTests
{
    [Fact]
    public void Defaults_are_private_and_simple()
    {
        var d = UserPreferences.Default;
        Assert.Equal(ThemeChoice.System, d.Theme);
        Assert.Equal(ToolbarPosition.Bottom, d.Toolbar);
        Assert.Equal("DuckDuckGo", d.DefaultSearchEngine);
        Assert.Equal(HomePageKind.QuickLinks, d.HomePage);
        Assert.Empty(d.QuickLinks); // RF-PER-03: nothing sponsored, nothing preloaded.
        Assert.False(d.DataSaver);
        Assert.False(d.DarkenPages);
        Assert.All(d.SearchEngines, e => Assert.Equal(PreferenceError.None, PreferencesValidator.CheckSearchEngine(e.Name, e.Template)));
    }

    [Fact]
    public void Changes_are_saved_and_survive_a_restart()
    {
        var store = new InMemoryPreferencesStore();
        var service = new PreferencesService(store);
        service.Update(p => p with { Theme = ThemeChoice.Dark, Accent = AccentChoice.Green, TextScale = 1.3, DataSaver = true });
        service.AddSearchEngine("Mi buscador", "https://buscar.example/?q=%s", makeDefault: true);

        var reopened = new PreferencesService(store).Current;

        Assert.Equal(ThemeChoice.Dark, reopened.Theme);
        Assert.Equal(AccentChoice.Green, reopened.Accent);
        Assert.Equal(1.3, reopened.TextScale);
        Assert.True(reopened.DataSaver);
        Assert.Equal("Mi buscador", reopened.DefaultSearchEngine);
        Assert.Equal("https://buscar.example/?q=%s", reopened.CurrentSearchEngine.Template);
    }

    [Fact]
    public void Change_notifies_at_once_and_only_when_something_changed()
    {
        var service = new PreferencesService();
        var count = 0;
        service.Changed += (_, _) => count++;

        service.Update(p => p with { HighContrast = true });
        service.Update(p => p with { HighContrast = true });

        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("", "https://b.example/?q=%s", PreferenceError.NameRequired)]
    [InlineData("B", "https://b.example/", PreferenceError.TemplateNeedsPlaceholder)]
    [InlineData("B", "http://b.example/?q=%s", PreferenceError.AddressMustBeHttps)]
    [InlineData("B", "javascript:alert('%s')", PreferenceError.AddressMustBeHttps)]
    [InlineData("DuckDuckGo", "https://b.example/?q=%s", PreferenceError.NameTaken)]
    [InlineData("B", "https://b.example/?q=%s", PreferenceError.None)]
    public void Search_engine_is_validated(string name, string template, PreferenceError expected)
    {
        var service = new PreferencesService();
        Assert.Equal(expected, service.AddSearchEngine(name, template, makeDefault: false));
    }

    [Fact]
    public void Removing_the_default_engine_falls_back_to_another_and_the_last_one_stays()
    {
        var service = new PreferencesService();
        service.RemoveSearchEngine("DuckDuckGo");
        Assert.Equal("Startpage", service.Current.DefaultSearchEngine);

        service.RemoveSearchEngine("Startpage");
        service.RemoveSearchEngine("Brave Search");
        Assert.Equal(PreferenceError.LastSearchEngine, service.RemoveSearchEngine("Mojeek"));
        Assert.Single(service.Current.SearchEngines);
    }

    [Fact]
    public void Home_url_must_be_https()
    {
        var service = new PreferencesService();
        Assert.Equal(PreferenceError.AddressMustBeHttps, service.SetHomeUrl("http://inicio.example/"));
        Assert.Equal(HomePageKind.QuickLinks, service.Current.HomePage);

        Assert.Equal(PreferenceError.None, service.SetHomeUrl("https://inicio.example/"));
        Assert.Equal(HomePageKind.Url, service.Current.HomePage);
    }

    [Fact]
    public void Text_scale_is_clamped()
    {
        var service = new PreferencesService();
        Assert.Equal(UserPreferences.MaxTextScale, service.Update(p => p with { TextScale = 9 }).TextScale);
        Assert.Equal(UserPreferences.MinTextScale, service.Update(p => p with { TextScale = 0.1 }).TextScale);
        Assert.Equal(1.0, service.Update(p => p with { TextScale = double.NaN }).TextScale);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"theme\":\"Neon\"}")]
    [InlineData("{\"searchEngines\":[{\"name\":\"X\",\"template\":\"http://x.example/%s\"}],\"homePage\":\"Url\",\"homeUrl\":\"file:///etc/passwd\"}")]
    [InlineData("{\"searchEngines\":null,\"quickLinks\":null,\"textScale\":1e99}")]
    public void A_damaged_or_hostile_document_gives_safe_values(string document)
    {
        var p = PreferencesService.Deserialize(document);

        Assert.NotEmpty(p.SearchEngines);
        Assert.All(p.SearchEngines, e => Assert.StartsWith("https://", e.Template, StringComparison.Ordinal));
        Assert.NotEqual(HomePageKind.Url, p.HomePage);
        Assert.InRange(p.TextScale, UserPreferences.MinTextScale, UserPreferences.MaxTextScale);
    }

    [Fact]
    public void Reset_returns_to_a_fresh_install()
    {
        var store = new InMemoryPreferencesStore();
        var service = new PreferencesService(store);
        service.Update(p => p with { Theme = ThemeChoice.Dark });

        service.Reset();

        Assert.Equal(PreferencesService.Serialize(UserPreferences.Default), PreferencesService.Serialize(service.Current));
        Assert.Null(store.Load());
    }
}
