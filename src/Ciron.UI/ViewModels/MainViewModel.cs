using CommunityToolkit.Mvvm.ComponentModel;

namespace Ciron.UI.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string Title { get; set; } = "Ciron";
}
