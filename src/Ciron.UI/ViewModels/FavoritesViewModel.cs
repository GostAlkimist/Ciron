using System.Collections.ObjectModel;
using System.Globalization;
using Ciron.Core.Favorites;
using Ciron.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ciron.UI.ViewModels;

public sealed class FavoriteItemViewModel(Favorite favorite, Action<Favorite> open, Action<Favorite> edit, Action<Favorite> move, Action<Favorite> delete)
{
    public Favorite Favorite { get; } = favorite;

    public string Title => Favorite.Title;

    public string Detail => Favorite.IsFolder ? Strings.Fav_Folder : Favorite.Uri?.Host ?? string.Empty;

    public string Glyph => Favorite.IsFolder ? "▸" : "★";

    public string OpenName => string.Format(CultureInfo.CurrentCulture, Strings.Fav_Open, Title);

    public string EditName => $"{Strings.Fav_Edit}: {Title}";

    public string MoveName => $"{Strings.Fav_Move}: {Title}";

    public string DeleteName => $"{Strings.Fav_Delete}: {Title}";

    public string EditText => Strings.Fav_Edit;

    public string MoveText => Strings.Fav_Move;

    public string DeleteText => Strings.Fav_Delete;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => open(favorite));

    public IRelayCommand EditCommand { get; } = new RelayCommand(() => edit(favorite));

    public IRelayCommand MoveCommand { get; } = new RelayCommand(() => move(favorite));

    public IRelayCommand DeleteCommand { get; } = new RelayCommand(() => delete(favorite));
}

/// <summary>
/// Favorites with folders (RF-FAV-01): save the current page, create folders, edit, move and
/// delete. Opening a favorite is the caller's job (it goes through the session and the Shield).
/// </summary>
public sealed partial class FavoritesViewModel : ViewModelBase
{
    private readonly FavoritesStore _store;
    private readonly Func<(string Title, Uri? Uri)> _currentPage;
    private readonly Action<Uri> _open;
    private readonly Stack<Favorite> _path = new();
    private Favorite? _editing;
    private Favorite? _moving;

    public FavoritesViewModel(FavoritesStore store, Func<(string Title, Uri? Uri)> currentPage, Action<Uri> open)
    {
        _store = store;
        _currentPage = currentPage;
        _open = open;
        Refresh();
    }

    public string TitleText => Strings.Fav_Title;

    public string CloseText => Strings.Fav_Close;

    public string AddPageText => Strings.Fav_AddPage;

    public string NewFolderText => Strings.Fav_NewFolder;

    public string FolderNameLabel => Strings.Fav_FolderName;

    public string UpText => Strings.Fav_Up;

    public string EmptyText => Strings.Fav_Empty;

    public string SaveText => Strings.Fav_Save;

    public string CancelEditText => Strings.Fav_CancelEdit;

    public string EditTitleLabel => Strings.Fav_EditTitle;

    public string EditAddressLabel => Strings.Fav_EditAddress;

    public string CancelMoveText => Strings.Fav_CancelMove;

    public string MoveHereText => string.Format(CultureInfo.CurrentCulture, Strings.Fav_MoveHere, _moving?.Title);

    public ObservableCollection<FavoriteItemViewModel> Items { get; } = [];

    public string LocationText => _path.Count == 0 ? Strings.Fav_Root : string.Join(" / ", _path.Reverse().Select(f => f.Title));

    public bool CanGoUp => _path.Count > 0;

    public bool IsEmpty => Items.Count == 0;

    public bool IsEditing => _editing is not null;

    public bool IsEditingAddress => _editing is { IsFolder: false };

    public bool IsMoving => _moving is not null;

    [ObservableProperty]
    public partial string NewFolderName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    private long? CurrentFolderId => _path.Count == 0 ? null : _path.Peek().Id;

    public void Refresh()
    {
        // Folders deleted elsewhere (or "Borrar todo") take us back to a folder that still exists.
        while (_path.Count > 0 && _store.Get(_path.Peek().Id) is null)
        {
            _path.Pop();
        }

        Items.Clear();
        foreach (var favorite in _store.List(CurrentFolderId))
        {
            Items.Add(new FavoriteItemViewModel(favorite, Open, BeginEdit, BeginMove, Delete));
        }

        OnPropertyChanged(string.Empty);
    }

    public void RefreshTexts() => Refresh();

    [RelayCommand]
    private void AddPage()
    {
        var (title, uri) = _currentPage();
        if (uri is null || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            Message = Strings.Fav_NoPage;
            return;
        }

        _store.Add(title, uri, CurrentFolderId);
        Message = Strings.Fav_Saved;
        Refresh();
    }

    [RelayCommand]
    private void NewFolder()
    {
        if (string.IsNullOrWhiteSpace(NewFolderName))
        {
            Message = Strings.Fav_NameRequired;
            return;
        }

        _store.AddFolder(NewFolderName, CurrentFolderId);
        NewFolderName = string.Empty;
        Message = string.Empty;
        Refresh();
    }

    [RelayCommand]
    private void GoUp()
    {
        if (_path.Count > 0)
        {
            _path.Pop();
            Refresh();
        }
    }

    [RelayCommand]
    private void SaveEdit()
    {
        if (_editing is not { } item)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            Message = Strings.Fav_NameRequired;
            return;
        }

        Uri? uri = null;
        if (!item.IsFolder
            && (!Uri.TryCreate(EditAddress.Trim(), UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
        {
            Message = Strings.Fav_BadAddress;
            return;
        }

        _store.Edit(item.Id, EditTitle, uri);
        _editing = null;
        Message = string.Empty;
        Refresh();
    }

    [RelayCommand]
    private void CancelEdit()
    {
        _editing = null;
        Refresh();
    }

    [RelayCommand]
    private void MoveHere()
    {
        if (_moving is { } item)
        {
            _store.Move(item.Id, CurrentFolderId);
            _moving = null;
            Refresh();
        }
    }

    [RelayCommand]
    private void CancelMove()
    {
        _moving = null;
        Refresh();
    }

    private void Open(Favorite favorite)
    {
        if (favorite.IsFolder)
        {
            _path.Push(favorite);
            Refresh();
        }
        else if (favorite.Uri is { } uri)
        {
            _open(uri);
        }
    }

    private void BeginEdit(Favorite favorite)
    {
        _editing = favorite;
        EditTitle = favorite.Title;
        EditAddress = favorite.Uri?.AbsoluteUri ?? string.Empty;
        Refresh();
    }

    private void BeginMove(Favorite favorite)
    {
        _moving = favorite;
        Refresh();
    }

    private void Delete(Favorite favorite)
    {
        _store.Delete(favorite.Id);
        if (_moving?.Id == favorite.Id)
        {
            _moving = null;
        }

        Refresh();
    }
}
