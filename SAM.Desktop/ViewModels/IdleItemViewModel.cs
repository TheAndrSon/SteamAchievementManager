using CommunityToolkit.Mvvm.ComponentModel;

namespace SAM.Desktop.ViewModels;

public partial class IdleItemViewModel : ObservableObject
{
    public IdleItemViewModel(GameItemViewModel game)
    {
        Game = game;
    }

    public GameItemViewModel Game { get; }
    public string Name => Game.Name;
    public string AppIdText => Game.AppIdText;

    [ObservableProperty]
    private string _status = "Ожидание";

    [ObservableProperty]
    private bool _isActive;
}
