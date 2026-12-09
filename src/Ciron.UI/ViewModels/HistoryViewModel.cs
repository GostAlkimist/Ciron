using System.Collections.ObjectModel;
using System.Globalization;
using Ciron.Core.History;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

public sealed class HistoryItemViewModel(HistoryEntry entry, Action<HistoryEntry> open, Action<HistoryEntry> delete)
{
    public string Title => entry.Title;

    public string Detail => $"{entry.Uri.Host} · {entry.Visited.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}";

    public string OpenName => string.Format(CultureInfo.CurrentCulture, Strings.Fav_Open, entry.Title);

    public string DeleteText => Strings.Hist_Delete;

    public string DeleteName => $"{Strings.Hist_Delete}: {entry.Title}";

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(entry));

    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => delete(entry));
}

/// <summary>History (RF-FAV-02): off until the user turns it on; local and encrypted.</summary>
public sealed partial class HistoryViewModel : ViewModelBase
{
    private readonly HistoryStore _store;
    private readonly Action<Uri> _open;
    private bool _loading;

    public HistoryViewModel(HistoryStore store, Action<Uri> open)
    {
        _store = store;
        _open = open;
        Refresh();
    }

    public string TitleText => Strings.Hist_Title;

    public string CloseText => Strings.Hist_Close;

    public string EnableText => Strings.Hist_Enable;

    public string HelpText => Strings.Hist_Help;

    public string SearchLabel => Strings.Hist_Search;

    public string EmptyText => Strings.Hist_Empty;

    public string ClearText => Strings.Hist_Clear;

    public ObservableCollection<HistoryItemViewModel> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    public void Refresh()
    {
        _loading = true;
        Enabled = _store.Enabled;
        _loading = false;

        Items.Clear();
        foreach (var entry in _store.Recent(200, Search))
        {
            Items.Add(new HistoryItemViewModel(entry, e => _open(e.Uri), e =>
            {
                _store.Delete(e.Id);
                Refresh();
            }));
        }

        OnPropertyChanged(string.Empty);
    }

    public void RefreshTexts() => Refresh();

    partial void OnEnabledChanged(bool value)
    {
        if (!_loading)
        {
            _store.Enabled = value;
            Refresh();
        }
    }

    partial void OnSearchChanged(string value)
    {
        if (!_loading)
        {
            Refresh();
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _store.Clear();
        Refresh();
    }
}
