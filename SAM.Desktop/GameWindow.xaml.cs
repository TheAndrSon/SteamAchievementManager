using System.Windows;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class GameWindow : Window
{
    public GameWindow(GameDetailsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Title = viewModel.Title;
        Services.WindowTheme.Apply(this);
    }
}
