using System.Windows;
using System.Windows.Input;
using SAM.Desktop.Services;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop;

public partial class AchievementFarmerWindow : Window
{
    private readonly AchievementFarmerViewModel _viewModel;

    public AchievementFarmerWindow(AchievementFarmerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        WindowTheme.Apply(this);
        Closed += (_, _) => _viewModel.Dispose();
    }

    private void OnNumberPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
