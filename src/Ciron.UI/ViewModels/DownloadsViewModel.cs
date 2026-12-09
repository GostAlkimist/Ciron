using System.Collections.ObjectModel;
using System.Globalization;
using Ciron.Core.Downloads;
using Ciron.UI.Platform;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

public sealed partial class DownloadItemViewModel : ViewModelBase
{
    private readonly DownloadItem _item;
    private readonly DownloadManager _manager;
    private readonly IExternalOpener? _opener;
    private readonly string? _mimeType;

    public DownloadItemViewModel(DownloadItem item, DownloadManager manager, IExternalOpener? opener, string? mimeType)
    {
        _item = item;
        _manager = manager;
        _opener = opener;
        _mimeType = mimeType;
    }

    public string Name => _item.Name;

    public string Detail => _item.State switch
    {
        DownloadState.Downloading => Strings.Download_InProgress,
        DownloadState.Completed => _item.Host,
        _ => _item.Problem ?? Strings.Download_Failed,
    };

    /// <summary>The warning shown before an installer can be opened (RF-NAV-08); empty for other files.</summary>
    public string Warning => _item.NeedsWarning ? Strings.Download_InstallerWarning : string.Empty;

    public bool NeedsWarning => _item.NeedsWarning;

    public bool CanOpen => _item.CanOpen;

    public string OpenText => Strings.Download_Open;

    public string AcceptText => Strings.Download_OpenAnyway;

    [RelayCommand]
    private void AcceptWarning() => _manager.AcceptWarning(_item);

    [RelayCommand]
    private void Open()
    {
        if (_item.CanOpen && _item.Path is { } path)
        {
            _opener?.OpenDownload(path, _mimeType);
        }
    }
}

/// <summary>The downloads screen (RF-NAV-08): the list, with a warning before an installer is opened.</summary>
public sealed partial class DownloadsViewModel : ViewModelBase
{
    private readonly DownloadManager _manager;
    private readonly IExternalOpener? _opener;

    public DownloadsViewModel(DownloadManager manager, IExternalOpener? opener)
    {
        _manager = manager;
        _opener = opener;
        Refresh();
    }

    public string TitleText => Strings.Download_Title;

    public string CloseText => Strings.Download_Close;

    public string EmptyText => Strings.Download_Empty;

    public string ClearText => Strings.Download_Clear;

    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public void Refresh()
    {
        Items.Clear();
        foreach (var item in _manager.Items)
        {
            Items.Add(new DownloadItemViewModel(item, _manager, _opener, null));
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void Clear() => _manager.Clear();
}
