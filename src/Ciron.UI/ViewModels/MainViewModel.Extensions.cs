using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using Ciron.Core;
using Ciron.Extensions.Runtime;
using Ciron.UI.Composition;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

/// <summary>One thing an extension offers for the current page, shown in the menu.</summary>
public sealed class ExtensionActionViewModel(string text, Func<Task> run)
{
    public string Text { get; } = text;

    public IAsyncRelayCommand RunCommand { get; } = new AsyncRelayCommand(run);
}

// What extensions add to the menu (RF-EXT-04, RF-EXT-07): their popup, their menu entries and
// "activate on this page". The view model only talks to the session and the extension runtime.
public sealed partial class MainViewModel
{
    private ExtensionRuntime? _extensionRuntime;
    private int _extensionActionsRequest;

    public ObservableCollection<ExtensionActionViewModel> ExtensionActions { get; } = [];

    private void ConnectExtensionRuntime(ExtensionServices extensions, BrowserSession session)
    {
        if (extensions.Runtime is not { } runtime)
        {
            return;
        }

        _extensionRuntime = runtime;
        session.AttachPageExtensions(new PageExtensionsAdapter(runtime));
        runtime.Suspended += (_, suspension) => Dispatcher.UIThread.Post(() =>
        {
            PageText = ExtensionsViewModel.SuspensionText(suspension); // RF-EXT-06: the user is told.
            Extensions?.Refresh();
        });
        runtime.Start();
        LinkDetectorExtension.Connect(extensions, session); // RF-QR-06
    }

    private async Task RefreshExtensionActionsAsync()
    {
        var request = ++_extensionActionsRequest;
        ExtensionActions.Clear();
        if (_extensionRuntime is not { } runtime || _session is not { } session || session.Tabs.Active is not { } tab)
        {
            return;
        }

        var key = PageExtensionsAdapter.Key(tab.Id);
        var page = tab.Uri is { } uri && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
        foreach (var action in runtime.Actions(key, page))
        {
            if (action.NeedsActivation)
            {
                ExtensionActions.Add(new ExtensionActionViewModel(
                    string.Format(CultureInfo.CurrentCulture, Strings.Ext_ActivateHere, action.Title),
                    async () =>
                    {
                        IsMenuOpen = false;
                        if (runtime.Activate(action.ExtensionId, key, page))
                        {
                            await session.ReloadAsync();
                        }
                    }));
            }

            if (action.HasPopup)
            {
                ExtensionActions.Add(new ExtensionActionViewModel(
                    string.Format(CultureInfo.CurrentCulture, Strings.Ext_OpenPopup, action.Title),
                    async () =>
                    {
                        IsMenuOpen = false;
                        var title = tab.Title;
                        await session.OpenLocalPageTabAsync(popupTab =>
                            runtime.OpenPopup(action.ExtensionId, PageExtensionsAdapter.Key(popupTab.Id), key, page, title)?.Html);
                    }));
            }
        }

        var selection = page is null ? null : await session.GetSelectedTextAsync();
        if (request != _extensionActionsRequest)
        {
            return; // The menu was opened again meanwhile.
        }

        foreach (var item in runtime.MenuItems(page, selection is not null))
        {
            ExtensionActions.Add(new ExtensionActionViewModel(
                string.Format(CultureInfo.CurrentCulture, Strings.Ext_MenuItem, item.ExtensionName, item.Title),
                () =>
                {
                    IsMenuOpen = false;
                    runtime.ClickMenu(item, key, page, selection);
                    return Task.CompletedTask;
                }));
        }
    }
}
