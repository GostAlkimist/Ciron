using Ciron.Core.Tabs;
using Ciron.UI.Resources;

namespace Ciron.UI.ViewModels;

/// <summary>One row of the tab list. A snapshot: the list is rebuilt when tabs change.</summary>
public sealed class TabItemViewModel(BrowserTab tab, bool isActive)
{
    public BrowserTab Tab { get; } = tab;

    public bool IsActive { get; } = isActive;

    public string Title { get; } = string.IsNullOrWhiteSpace(tab.Title) ? tab.Uri?.Host ?? Strings.Tab_Untitled : tab.Title!;

    public string Host { get; } = tab.Uri?.Host ?? string.Empty;

    public string CloseName => Strings.Tab_Close;
}
