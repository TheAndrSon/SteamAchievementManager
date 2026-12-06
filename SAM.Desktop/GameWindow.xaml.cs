using System.Windows;
using SAM.Desktop.Services;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class GameWindow : Window
{
    private readonly PlaytimeSession _playtime = new();

    public GameWindow(GameDetailsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Title = viewModel.Title;
        Services.WindowTheme.Apply(this);
        Loaded += (_, _) => _playtime.Start(viewModel.AppId, viewModel.SteamId);
        Closed += (_, _) => _playtime.Dispose();
    }
}
