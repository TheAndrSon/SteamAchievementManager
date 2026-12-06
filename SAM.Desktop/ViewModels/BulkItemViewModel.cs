using CommunityToolkit.Mvvm.ComponentModel;
using SAM.Desktop.Services;

namespace SAM.Desktop.ViewModels;

public partial class BulkItemViewModel : ObservableObject
{
    public BulkItemViewModel(GameItemViewModel game)
    {
        Game = game;
        _status = App.GetString("Bulk.Status.Waiting");
    }

    public GameItemViewModel Game { get; }
    public string Name => Game.Name;
    public string AppIdText => Game.AppIdText;

    [ObservableProperty]
    private BulkItemState? _state;

    [ObservableProperty]
    private string _status;

    [ObservableProperty]
    private string _message = "";

    partial void OnStateChanged(BulkItemState? value)
    {
        Status = value switch
        {
            BulkItemState.Success => App.GetString("Bulk.Status.Success"),
            BulkItemState.Failed => App.GetString("Bulk.Status.Failed"),
            BulkItemState.Skipped => App.GetString("Bulk.Status.Skipped"),
            _ => App.GetString("Bulk.Status.Waiting"),
        };
    }
}
