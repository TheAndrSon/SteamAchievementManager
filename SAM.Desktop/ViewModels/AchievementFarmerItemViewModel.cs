using CommunityToolkit.Mvvm.ComponentModel;

namespace SAM.Desktop.ViewModels;

public partial class AchievementFarmerItemViewModel : ObservableObject
{
    public AchievementFarmerItemViewModel(GameItemViewModel game)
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

    [ObservableProperty]
    private int _unlocked;

    [ObservableProperty]
    private int _total;

    public bool IsFinished { get; set; }

    public string ProgressText => Total <= 0 ? "—" : $"{Unlocked}/{Total}";

    partial void OnUnlockedChanged(int value)
    {
        OnPropertyChanged(nameof(ProgressText));
    }

    partial void OnTotalChanged(int value)
    {
        OnPropertyChanged(nameof(ProgressText));
    }
}
